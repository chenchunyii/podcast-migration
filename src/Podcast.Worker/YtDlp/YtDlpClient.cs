using System.Diagnostics;

namespace Podcast.Worker.YtDlp
{
    public class YtDlpClient
    {
        public record VideoListItem(string Id, string Title);
        public record VideoDetail(string Id, string LiveStatus, DateTime? PubDateUtc);

        private readonly string _exe = "yt-dlp";

        // 列出頻道或播放清單最新的影片 ID
        public async Task<string[]> GetLatestIdsAsync(string url, int count, CancellationToken ct)
        {
            string output = await RunAsync(
                ["--flat-playlist", "--playlist-end", count.ToString(), "--print", "id", "--", url], ct);
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        public async Task<string[]> GetLatestLiveVideoInfoAsync(string url, int count, CancellationToken ct)
        {
            string output = await RunAsync(
                [
                    "--flat-playlist",
                    "--playlist-end",
                    count.ToString(),
                    "--print",
                    "%(id)s\t%(title)s\t%(live_status)s",
                    "--extractor-args", "youtube:lang=zh-TW",
                    url
                ], ct);
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        // 只讀播放清單頁：快，一次請求。flat-playlist 拿不到 live_status 與時間，所以只取 id 和標題
        public async Task<IReadOnlyList<VideoListItem>> ListVideosAsync(string url, int count, CancellationToken ct)
        {
            string output = await RunAsync(
                [
                    "--flat-playlist",
                    "--playlist-end", count.ToString(),
                    "--print", "%(id)s\t%(title)s",
                    // YouTube 可能依地區回傳翻譯過的標題；RssSyncJob 要用標題比對，所以固定取 zh-TW 原標題
                    "--extractor-args", "youtube:lang=zh-TW",
                    "--socket-timeout", "30",
                    "--", url
                ], ct);

            List<VideoListItem> items = [];
            foreach (string line in SplitLines(output))
            {
                // 只切第一個 \t：id 不會有 \t，其餘全部當標題，避免標題含 \t 時被切斷
                string[] parts = line.Split('\t', 2);
                if (parts.Length != 2)
                {
                    throw new FormatException($"yt-dlp 清單輸出格式不符：{line}");
                }

                items.Add(new VideoListItem(parts[0], parts[1].Trim()));
            }

            return items;
        }

        // 單支完整資訊：慢，只對新 ID 呼叫
        public async Task<VideoDetail> GetVideoDetailAsync(string videoId, CancellationToken ct)
        {
            string output = await RunAsync(
                [
                    "--skip-download", "--no-playlist",
                    // release_timestamp（直播開播時間）優先，沒有才用 timestamp；兩者都沒有時印 NA
                    "--print", "%(id)s\t%(live_status)s\t%(release_timestamp,timestamp)s",
                    "--extractor-args", "youtube:lang=zh-TW",
                    "--socket-timeout", "30",
                    "--", $"https://www.youtube.com/watch?v={videoId}"
                ], ct);

            string line = SplitLines(output).FirstOrDefault()
                ?? throw new FormatException($"yt-dlp 沒有輸出影片資訊：{videoId}");

            string[] parts = line.Split('\t');
            if (parts.Length != 3)
            {
                throw new FormatException($"yt-dlp 影片資訊格式不符：{line}");
            }

            // 預定中的直播沒有時間欄位，yt-dlp 會印 NA → 轉成 null
            DateTime? pubDateUtc = long.TryParse(parts[2], out long unixSeconds)
                ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime
                : null;

            return new VideoDetail(parts[0], parts[1], pubDateUtc);
        }

        private static string[] SplitLines(string output)
        {
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        // 產生 {id}.info.json 與 {id}.{語言}.json3，不下載影片
        public Task DownloadInfoAndSubsAsync(string videoId, string dir, CancellationToken ct)
        {
            return RunAsync([
            "--skip-download", "--no-playlist",
            // "--write-info-json", 擺在下一個階段下載，現階段還不是處理重點
            "--write-subs", "--write-auto-subs",
            "--sub-langs", "zh-TW",
            "--sub-format", "json3",
            "--sleep-subtitles", "3",
            "-P", dir, "-o", "%(id)s.%(ext)s",
            "--", $"https://www.youtube.com/watch?v={videoId}"
            ], ct);
        }

        private async Task<string> RunAsync(string[] args, CancellationToken ct)
        {
            ProcessStartInfo psi = new(_exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (string arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(5));

            using Process p = Process.Start(psi)
                        ?? throw new InvalidOperationException("無法啟動 yt-dlp");

            try
            {
                // 兩個輸出要同時讀，否則緩衝區滿了會卡死
                Task<string> stdout = p.StandardOutput.ReadToEndAsync(cts.Token);
                Task<string> stderr = p.StandardError.ReadToEndAsync(cts.Token);
                await Task.WhenAll(stdout, stderr, p.WaitForExitAsync(cts.Token));

                return p.ExitCode != 0 ? throw new InvalidOperationException($"yt-dlp 失敗（{p.ExitCode}）：{await stderr}") : await stdout;
            }
            catch (OperationCanceledException)
            {
                if (!p.HasExited)
                {
                    p.Kill(entireProcessTree: true);
                }

                throw;
            }
        }
    }
}