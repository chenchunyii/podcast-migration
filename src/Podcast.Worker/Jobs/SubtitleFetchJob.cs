using Microsoft.EntityFrameworkCore;
using Podcast.Data;
using Podcast.Data.Entities;
using Podcast.Data.Enums;
using Podcast.Worker.Subtitles;
using Podcast.Worker.YtDlp;

namespace Podcast.Worker.Jobs
{
    /// <summary>
    /// 處理 WaitingSubtitle 的集數：下載字幕 → 解析 → 寫入 segments。
    /// </summary>
    public class SubtitleFetchJob
    (
        IDbContextFactory<PodcastDbContext> dbFactory,
        YtDlpClient ytDlp,
        TranscriptWriter writer,
        TimeProvider timeProvider,
        ILogger<SubtitleFetchJob> logger) : BackgroundService
    {
        private const int MaxAttempts = 5;

        /// <summary>對應 subtitle_error 的欄位長度。</summary>
        private const int MaxErrorLength = 1000;

        /// <summary>上架超過這個時間仍沒有字幕，就改用轉錄。</summary>
        private static readonly TimeSpan SubtitleWaitLimit = TimeSpan.FromDays(3);

        /// <summary>每集之間的間隔，避免被 YouTube 擋。</summary>
        private static readonly TimeSpan DelayBetweenEpisodes = TimeSpan.FromSeconds(30);

        private sealed record PendingEpisode(long Id, string YoutubeId, DateTime PubDate);

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            using PeriodicTimer timer = new(TimeSpan.FromHours(1));
            do
            {
                try
                {
                    await RunOnceAsync(ct);
                }
                catch (YtDlpBlockedException ex)
                {
                    // 不是這一集的問題：不加 attempts，也不繼續試其他集，免得被擋更久
                    logger.LogWarning(ex, "被 YouTube 限流或要求驗證，結束這一輪，等待下次排程");
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "字幕抓取失敗，等待下次排程");
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }

        private async Task RunOnceAsync(CancellationToken ct)
        {
            List<PendingEpisode> pending = await GetPendingAsync(ct);
            logger.LogInformation("等待字幕的集數：{Count} 筆", pending.Count);

            for (int i = 0; i < pending.Count; i++)
            {
                if (i > 0)
                {
                    await Task.Delay(DelayBetweenEpisodes, ct);
                }

                PendingEpisode episode = pending[i];
                try
                {
                    await ProcessAsync(episode, ct);
                }
                // 被擋時往外丟，由 ExecuteAsync 結束這一輪
                catch (Exception ex) when (ex is not YtDlpBlockedException && !ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "集數 {Id}（{YoutubeId}）抓取字幕失敗", episode.Id, episode.YoutubeId);
                    await RecordFailureAsync(episode.Id, ex.Message, ct);
                }
            }
        }

        private async Task<List<PendingEpisode>> GetPendingAsync(CancellationToken ct)
        {
            await using PodcastDbContext db = await dbFactory.CreateDbContextAsync(ct);

            // 有手動修正的集數 TranscriptWriter 不會覆蓋，在這裡先排除，避免每輪都白抓一次字幕
            return await db.Episodes
                .Where(e => e.SubtitleStatus == SubtitleStatus.WaitingSubtitle)
                .Where(e => !db.Segments.Any(s => s.EpisodeId == e.Id && s.EditedAt != null))
                .OrderByDescending(e => e.PubDate)
                .Select(e => new PendingEpisode(e.Id, e.YoutubeId, e.PubDate))
                .ToListAsync(ct);
        }

        private async Task ProcessAsync(PendingEpisode episode, CancellationToken ct)
        {
            IReadOnlyList<SubtitleLine>? lines = await DownloadAndParseAsync(episode.YoutubeId, ct);
            if (lines is null)
            {
                await HandleNoSubtitleAsync(episode, ct);
                return;
            }

            bool written = await writer.ReplaceAsync(episode.Id, lines, Source.YouTube, model: null, ct);
            if (written)
            {
                logger.LogInformation("集數 {Id}（{YoutubeId}）寫入 {Count} 段逐字稿",
                    episode.Id, episode.YoutubeId, lines.Count);
            }
            else
            {
                logger.LogWarning("集數 {Id}（{YoutubeId}）有手動修正過的段落，不覆蓋", episode.Id, episode.YoutubeId);
            }
        }

        /// <summary>影片還沒有字幕時回傳 null。</summary>
        private async Task<IReadOnlyList<SubtitleLine>?> DownloadAndParseAsync(string youtubeId, CancellationToken ct)
        {
            DirectoryInfo dir = Directory.CreateTempSubdirectory("podcast-subs-");
            try
            {
                string? path = await ytDlp.DownloadSubtitleAsync(youtubeId, dir.FullName, ct);
                if (path is null)
                {
                    return null;
                }

                await using FileStream stream = File.OpenRead(path);
                return await Json3Parser.ParseAsync(stream, ct);
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }

        /// <summary>還沒有字幕是正常情況，不算失敗；等超過期限才改用轉錄。</summary>
        private async Task HandleNoSubtitleAsync(PendingEpisode pending, CancellationToken ct)
        {
            DateTime now = timeProvider.GetUtcNow().UtcDateTime;
            if (now - pending.PubDate <= SubtitleWaitLimit)
            {
                logger.LogInformation("集數 {Id}（{YoutubeId}）還沒有字幕，下一輪再試", pending.Id, pending.YoutubeId);
                return;
            }

            await using PodcastDbContext db = await dbFactory.CreateDbContextAsync(ct);
            Episode? episode = await FindWaitingAsync(db, pending.Id, ct);
            if (episode is null)
            {
                return;
            }

            episode.SubtitleStatus = SubtitleStatus.NeedsTranscription;
            episode.SubtitleUpdatedAt = now;
            _ = await db.SaveChangesAsync(ct);

            logger.LogInformation("集數 {Id}（{YoutubeId}）超過 {Days} 天沒有字幕，改為等待轉錄",
                pending.Id, pending.YoutubeId, SubtitleWaitLimit.TotalDays);
        }

        private async Task RecordFailureAsync(long episodeId, string error, CancellationToken ct)
        {
            await using PodcastDbContext db = await dbFactory.CreateDbContextAsync(ct);
            Episode? episode = await FindWaitingAsync(db, episodeId, ct);
            if (episode is null)
            {
                return;
            }

            episode.SubtitleAttempts++;
            episode.SubtitleError = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;

            if (episode.SubtitleAttempts >= MaxAttempts)
            {
                episode.SubtitleStatus = SubtitleStatus.Failed;
                episode.SubtitleUpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
                logger.LogError("集數 {Id} 失敗達 {Max} 次，改為 Failed，需要人工處理", episodeId, MaxAttempts);
            }

            _ = await db.SaveChangesAsync(ct);
        }

        /// <summary>重新讀取集數；處理期間狀態已被改掉（例如人工修改）時回傳 null，不去覆蓋。</summary>
        private static Task<Episode?> FindWaitingAsync(PodcastDbContext db, long episodeId, CancellationToken ct)
        {
            return db.Episodes.SingleOrDefaultAsync(
                e => e.Id == episodeId && e.SubtitleStatus == SubtitleStatus.WaitingSubtitle, ct);
        }
    }
}
