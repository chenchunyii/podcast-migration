using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Podcast.Data;
using Podcast.Data.Entities;

namespace Podcast.Worker.Jobs
{
    public partial class RssSyncJob
    (
        IDbContextFactory<PodcastDbContext> dbFactory,
        IHttpClientFactory httpFactory,
        IConfiguration config,
        ILogger<RssSyncJob> logger
    ) : BackgroundService
    {
        /// <summary>註冊與取用 HttpClient 共用的名稱，避免打錯字時拿到未設定的預設 client。</summary>
        public const string HttpClientName = "PodcastRss";

        /// <summary>每輪只處理 RSS 最新的幾筆，舊集數交給 Backfill。</summary>
        private const int TakeLatest = 20;

        private static readonly XNamespace Itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";

        /// <summary>上一輪拿到的 ETag，跨輪保留；worker 重啟後第一輪會抓完整 feed。</summary>
        private EntityTagHeaderValue? lastETag;

        /// <summary>
        /// 上一輪解析出的 items，與 lastETag 一起更新。
        /// 304 只代表 RSS 沒變，DB 裡等待比對的集數可能已經變了（YouTubeSyncJob 剛建立），
        /// 所以 304 時仍要拿這份資料再比對一次。
        /// </summary>
        private List<RssItem>? lastItems;

        private sealed record RssItem(string Guid, string Title, string? AudioUrl, int? DurationSec);

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            string feedUrl = config["Rss:FeedUrl"]
                ?? throw new InvalidOperationException("找不到設定 Rss:FeedUrl，請確認 appsettings.json。");

            using PeriodicTimer timer = new(TimeSpan.FromHours(1));
            do
            {
                try
                {
                    List<RssItem> items = await FetchLatestItemsAsync(feedUrl, ct);
                    await SyncAsync(items, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "RSS 同步失敗，等待下次排程");
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }

        /// <summary>
        /// 下載 RSS 並取出最新幾筆 item。feed 沒變動（304）時回傳上一輪的 items。
        /// </summary>
        private async Task<List<RssItem>> FetchLatestItemsAsync(string feedUrl, CancellationToken ct)
        {
            HttpClient http = httpFactory.CreateClient(HttpClientName);

            using HttpRequestMessage req = new(HttpMethod.Get, feedUrl);
            // 兩個都有才送 If-None-Match：收到 304 時一定有上一輪的 items 可以用
            if (lastETag is not null && lastItems is not null)
            {
                req.Headers.IfNoneMatch.Add(lastETag);
            }

            using HttpResponseMessage resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (resp.StatusCode == HttpStatusCode.NotModified && lastItems is not null)
            {
                logger.LogInformation("RSS 沒有變動（304），沿用上一輪的 {Count} 筆重新比對", lastItems.Count);
                return lastItems;
            }
            _ = resp.EnsureSuccessStatusCode();

            await using Stream stream = await resp.Content.ReadAsStreamAsync(ct);
            XDocument doc = await XDocument.LoadAsync(stream, LoadOptions.None, ct);

            List<RssItem> items = [];
            foreach (XElement item in doc.Descendants("item").Take(TakeLatest))
            {
                string? guid = item.Element("guid")?.Value.Trim();
                string? title = item.Element("title")?.Value;
                if (string.IsNullOrEmpty(guid) || string.IsNullOrWhiteSpace(title))
                {
                    logger.LogWarning("RSS item 缺少 guid 或 title，略過");
                    continue;
                }

                string? audioUrl = item.Element("enclosure")?.Attribute("url")?.Value;
                int? duration = int.TryParse(item.Element(Itunes + "duration")?.Value, NumberStyles.None,
                    CultureInfo.InvariantCulture, out int sec) ? sec : null;

                items.Add(new RssItem(guid, title.Trim(), audioUrl, duration));
            }

            // 解析成功才一起更新：中途失敗的話，下一輪仍會重抓完整 feed
            lastETag = resp.Headers.ETag;
            lastItems = items;
            return items;
        }

        /// <summary>
        /// 把 RSS item 比對到 episode 並補上音檔資訊，整輪只 SaveChanges 一次。
        /// </summary>
        private async Task SyncAsync(List<RssItem> items, CancellationToken ct)
        {
            await using PodcastDbContext db = await dbFactory.CreateDbContextAsync(ct);

            // a. 已經有 guid 的集數代表同步過，跳過
            List<string> guids = [.. items.Select(x => x.Guid)];
            List<string> existingGuids = await db.Episodes
                                            .Where(e => e.SoundonGuid != null && guids.Contains(e.SoundonGuid))
                                            .Select(e => e.SoundonGuid!)
                                            .ToListAsync(ct);
            HashSet<string> existingSet = [.. existingGuids];
            List<RssItem> pending = [.. items.Where(x => !existingSet.Contains(x.Guid))];

            if (pending.Count == 0)
            {
                logger.LogInformation("RSS 最新 {Count} 筆都已同步", items.Count);
                return;
            }

            // b. 等待 RSS 的集數通常只有幾筆，一次撈出來在記憶體比對，不要每個 item 查一次 DB
            List<Episode> waiting = await db.Episodes
                                        .Where(e => e.SoundonGuid == null)
                                        .ToListAsync(ct);
            Dictionary<string, Episode> byTitle = [];
            foreach (Episode ep in waiting)
            {
                if (!byTitle.TryAdd(NormalizeTitle(ep.Title), ep))
                {
                    logger.LogWarning("有多筆集數標題相同，無法自動比對：{Title}（episode {Id}）", ep.Title, ep.Id);
                }
            }

            // c. 逐筆比對
            int matched = 0;
            foreach (RssItem item in pending)
            {
                if (!byTitle.Remove(NormalizeTitle(item.Title), out Episode? episode))
                {
                    // 通常是 YouTube 還沒掃到，或創作者改了標題（需要人工補 soundon_guid）
                    logger.LogWarning("RSS 集數比對不到：Title={Title}, Guid={Guid}", item.Title, item.Guid);
                    continue;
                }

                episode.SoundonGuid = item.Guid;
                episode.AudioUrl = item.AudioUrl;
                episode.DurationSec = item.DurationSec;
                episode.Title = item.Title;
                episode.EpisodeNumber = ParseEpisodeNumber(item.Title);
                matched++;

                logger.LogInformation("集數 {Id} 比對成功：{Title}", episode.Id, item.Title);
            }

            // d. 整輪存一次
            if (matched > 0)
            {
                _ = await db.SaveChangesAsync(ct);
            }
            logger.LogInformation("RSS 同步完成：待處理 {Pending} 筆，比對成功 {Matched} 筆", pending.Count, matched);
        }

        /// <summary>Trim + NFKC（全形轉半形等）+ 連續空白壓成一個。</summary>
        private static string NormalizeTitle(string title)
        {
            string normalized = title.Trim().Normalize(NormalizationForm.FormKC);
            return WhitespaceRegex().Replace(normalized, " ");
        }

        /// <summary>只認標題開頭的「EP數字.」，避免把「大題解剖 EP2」這類子系列解析成集數。</summary>
        private static int? ParseEpisodeNumber(string title)
        {
            Match m = EpisodeNumberRegex().Match(title);
            return m.Success && int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out int n) ? n : null;
        }

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespaceRegex();

        [GeneratedRegex(@"^EP(\d+)\.", RegexOptions.IgnoreCase)]
        private static partial Regex EpisodeNumberRegex();
    }
}
