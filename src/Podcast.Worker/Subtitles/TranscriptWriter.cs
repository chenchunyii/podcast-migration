using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Podcast.Data;
using Podcast.Data.Entities;
using Podcast.Data.Enums;

namespace Podcast.Worker.Subtitles
{
    /// <summary>
    /// 把整集逐字稿寫入 segments 並更新集數狀態。SubtitleFetchJob、Backfill 與之後的轉錄共用。
    /// </summary>
    public class TranscriptWriter(IDbContextFactory<PodcastDbContext> dbFactory, TimeProvider timeProvider)
    {
        /// <summary>RSS 音檔開頭比 YouTube 影片多一段約 41 秒的節目介紹。</summary>
        private const int YouTubeOffsetMs = 41_000;

        /// <summary>
        /// 以 lines 取代該集所有 segments，並把狀態改為 Fetched。全部成功或全部不變。
        /// </summary>
        /// <param name="model">轉錄模型；YouTube 字幕為 null。</param>
        /// <returns>true：已寫入。false：該集有手動修正過的段落，沒有做任何變更。</returns>
        public async Task<bool> ReplaceAsync(
            long episodeId, IReadOnlyList<SubtitleLine> lines, Source source, string? model, CancellationToken ct)
        {
            // Fetched 的集數一定要有逐字稿和來源，在動到資料庫之前就擋下來
            if (lines.Count == 0)
            {
                throw new ArgumentException("逐字稿不能是空的", nameof(lines));
            }
            if (source == Source.None)
            {
                throw new ArgumentException("必須指定逐字稿來源", nameof(source));
            }

            await using PodcastDbContext db = await dbFactory.CreateDbContextAsync(ct);

            // ExecuteDeleteAsync 會立刻執行，不等 SaveChanges，所以要自己開 transaction。
            // 沒有 Commit 就離開（return 或例外）時，Dispose 會自動 rollback
            await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(ct);

            // 先刪「沒改過的」，再看有沒有剩下，而不是先查再刪：
            // 先查再刪的話，查完到刪除之間若有人存了修正，那筆修正會被刪掉
            _ = await db.Segments
                    .Where(s => s.EpisodeId == episodeId && s.EditedAt == null)
                    .ExecuteDeleteAsync(ct);

            // 這必須是 transaction 裡的第一個查詢：MySQL（REPEATABLE READ）在第一次查詢時才固定快照，
            // 若前面先查過別的，這裡會看不到等待刪除期間別人剛存的修正
            if (await db.Segments.AnyAsync(s => s.EpisodeId == episodeId, ct))
            {
                return false;
            }

            Episode episode = await db.Episodes.SingleAsync(e => e.Id == episodeId, ct);
            // 只在來源改變時設定 offset：少數集數剪輯不同，需要人工調整 offset_ms，重抓字幕時不能蓋掉。
            // 轉錄用的就是 RSS 音檔，時間軸相同，所以是 0
            if (episode.TranscriptSource != source)
            {
                episode.OffsetMs = source == Source.YouTube ? YouTubeOffsetMs : 0;
            }
            episode.TranscriptSource = source;
            episode.TranscriptModel = model;
            episode.SubtitleStatus = SubtitleStatus.Fetched;
            episode.SubtitleError = null;
            // TimestampInterceptor 只處理 CreatedAt / UpdatedAt
            episode.SubtitleUpdatedAt = timeProvider.GetUtcNow().UtcDateTime;

            db.Segments.AddRange(lines.Select(line => new Segment
            {
                EpisodeId = episodeId,
                StartMs = line.StartMs,
                EndMs = line.EndMs,
                Text = line.Text
            }));

            _ = await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
    }
}
