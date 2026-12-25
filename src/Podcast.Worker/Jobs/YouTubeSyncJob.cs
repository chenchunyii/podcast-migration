using Microsoft.EntityFrameworkCore;
using Podcast.Data;
using Podcast.Data.Entities;
using Podcast.Data.Enums;
using Podcast.Worker.YtDlp;

namespace Podcast.Worker.Jobs
{
    public class YouTubeSyncJob(
        IDbContextFactory<PodcastDbContext> dbFactory,
        YtDlpClient ytDlp,
        IConfiguration config,
        ILogger<YouTubeSyncJob> logger) : BackgroundService
    {
        /// <summary>
        /// 沒有權限就看不到內容、也抓不到字幕的 availability。用黑名單：
        /// 一般影片目前沒有值，但 yt-dlp 之後若改填 public，白名單會把所有影片默默跳過。
        /// </summary>
        private static readonly HashSet<string> SkippedAvailability = ["subscriber_only", "premium_only", "needs_auth"];

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            string channelUrl = config["YouTube:ChannelUrl"]
                ?? throw new InvalidOperationException("找不到設定 YouTube:ChannelUrl，請確認 appsettings.json。");

            using PeriodicTimer timer = new(TimeSpan.FromHours(1));

            do
            {
                await using PodcastDbContext db = await dbFactory.CreateDbContextAsync(ct);

                try
                {
                    IReadOnlyList<YtDlpClient.VideoListItem> listed = await ytDlp.ListVideosAsync($"{channelUrl.TrimEnd('/')}/streams", 20, ct);

                    // 會員限定等影片在這裡就濾掉，後面全部用 youtubeData：
                    // 否則 GetVideoDetailAsync 會失敗，每輪都報錯並多等 30 秒
                    List<YtDlpClient.VideoListItem> youtubeData = [];
                    foreach (YtDlpClient.VideoListItem item in listed)
                    {
                        if (item.Availability is not null && SkippedAvailability.Contains(item.Availability))
                        {
                            logger.LogInformation("影片 {YoutubeId} 跳過：Availability={Availability}, Title={Title}",
                                item.Id, item.Availability, item.Title);
                            continue;
                        }
                        youtubeData.Add(item);
                    }

                    List<string> youtubeIds = [.. youtubeData.Select(x => x.Id)];
                    List<string> existing = await db.Episodes
                                                .Where(e => youtubeIds.Contains(e.YoutubeId))
                                                .Select(e => e.YoutubeId)
                                                .ToListAsync(ct);

                    HashSet<string> existingSet = [.. existing];
                    List<YtDlpClient.VideoListItem> notExistingData = [.. youtubeData.Where(x => !existingSet.Contains(x.Id))];

                    foreach (YtDlpClient.VideoListItem data in notExistingData)
                    {
                        try
                        {
                            YtDlpClient.VideoDetail youtubeDataDetail = await ytDlp.GetVideoDetailAsync(data.Id, ct);

                            if (youtubeDataDetail.LiveStatus != "was_live" || youtubeDataDetail.PubDateUtc is null)
                            {
                                logger.LogInformation("影片 {YoutubeId} 跳過：LiveStatus={LiveStatus}, PubDateUtc={PubDateUtc}",
                                    data.Id, youtubeDataDetail.LiveStatus, youtubeDataDetail.PubDateUtc);
                                continue;
                            }

                            Episode episode = new()
                            {
                                YoutubeId = data.Id,
                                Title = data.Title,
                                PubDate = (DateTime)youtubeDataDetail.PubDateUtc,
                                SubtitleStatus = SubtitleStatus.WaitingSubtitle
                            };

                            _ = db.Episodes.Add(episode);
                            _ = await db.SaveChangesAsync(ct);

                            logger.LogInformation("影片 {YoutubeId} 成功寫入 db", data.Id);

                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            logger.LogError(ex, "影片 {YoutubeId} 處理失敗，下一輪再試", data.Id);
                            db.ChangeTracker.Clear();
                        }
                        finally
                        {
                            await Task.Delay(TimeSpan.FromSeconds(30), ct);
                        }

                    }

                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "本次執行失敗，等待下次排程");
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
    }
}