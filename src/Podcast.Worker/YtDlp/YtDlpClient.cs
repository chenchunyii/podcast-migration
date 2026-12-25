using System.Diagnostics;
using System.Text.Json.Serialization.Metadata;

namespace Podcast.Worker.YtDlp
{
    public class YtDlpClient
    {
        public record VideoListItem(string Id, string Title, string? Availability);
        public record VideoDetail(string Id, string LiveStatus, DateTime? PubDateUtc);
        private const string SubtitleLang = "zh-TW";

        private readonly string _exe = "yt-dlp";

        // 多個 Job 共用這個 singleton，一次只跑一個 yt-dlp，避免同時打 YouTube 被擋
        private readonly SemaphoreSlim _gate = new(1, 1);

        // 只讀播放清單頁：快，一次請求。flat-playlist 拿不到 live_status 與時間，所以只取 id、availability 和標題。
        // availability 在會員限定影片是 subscriber_only，一般影片沒有值（null）
        public async Task<IReadOnlyList<VideoListItem>> ListVideosAsync(string url, int count, CancellationToken ct)
        {
            string output = await RunAsync(
                [
                    "--flat-playlist",
                    "--playlist-end", count.ToString(),
                    "--print", "%(id)s\t%(availability)s\t%(title)s",
                    // YouTube 可能依地區回傳翻譯過的標題；RssSyncJob 要用標題比對，所以固定取 zh-TW 原標題
                    "--extractor-args", "youtube:lang=zh-TW",
                    "--socket-timeout", "30",
                    "--", url
                ], ct);

            List<VideoListItem> items = [];
            foreach (string line in SplitLines(output))
            {
                // 只切前兩個 \t：id 與 availability 不會有 \t，其餘全部當標題，避免標題含 \t 時被切斷
                string[] parts = line.Split('\t', 3);
                if (parts.Length != 3)
                {
                    throw new FormatException($"yt-dlp 清單輸出格式不符：{line}");
                }

                // yt-dlp 沒有值時印 NA，在這裡轉成 null，不讓輸出格式的細節外流到 Job
                string? availability = parts[1] == "NA" ? null : parts[1];

                // 三個參數都是 string，用具名參數避免順序對錯時編譯器抓不到
                items.Add(new VideoListItem(Id: parts[0], Title: parts[2].Trim(), Availability: availability));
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

        // yt-dlp 沒有專屬的 exit code，只能比對錯誤訊息；yt-dlp 改了文字的話，會退回當成一般錯誤
        private static bool IsBlocked(string error)
        {
            return error.Contains("HTTP Error 429", StringComparison.OrdinalIgnoreCase)
                || error.Contains("Sign in to confirm you", StringComparison.OrdinalIgnoreCase);
        }

        private static string[] SplitLines(string output)
        {
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        /// <summary>
        /// 下載頻道上傳的 zh-TW 字幕（json3）到 dir，回傳檔案路徑；影片還沒有字幕時回傳 null。
        /// dir 由呼叫端建立與刪除，且每次都要是空的資料夾，避免把舊檔案當成這次的結果。
        /// </summary>
        public async Task<string?> DownloadSubtitleAsync(string videoId, string dir, CancellationToken ct)
        {
            _ = await RunAsync(
                [
                    "--skip-download", "--no-playlist",
                    // 不加 --write-auto-subs：自動字幕可能是「英文辨識再翻成中文」的錯誤內容
                    "--write-subs",
                    "--sub-langs", SubtitleLang,
                    "--sub-format", "json3",
                    "--socket-timeout", "30",
                    "-P", dir, "-o", "%(id)s.%(ext)s",
                    "--", $"https://www.youtube.com/watch?v={videoId}"
                ], ct);

            // 沒有字幕時 yt-dlp 的 exit code 仍是 0，只是不產生檔案，所以用檔案是否存在判斷
            string path = Path.Combine(dir, $"{videoId}.{SubtitleLang}.json3");
            if (File.Exists(path))
            {
                return path;
            }

            // 沒有 json3 格式時 yt-dlp 會改存 vtt。這是「有字幕但格式不符」，不能當成沒有字幕
            string? other = Directory.EnumerateFiles(dir, $"{videoId}.{SubtitleLang}.*").FirstOrDefault();
            return other is null
                ? null
                : throw new FormatException($"字幕格式不是 json3：{Path.GetFileName(other)}");
        }

        private async Task<string> RunAsync(string[] args, CancellationToken ct)
        {
            // 排隊時間不算進 RunProcessAsync 的 5 分鐘逾時；WaitAsync 要在 try 外面，沒拿到鎖就不能 Release
            await _gate.WaitAsync(ct);
            try
            {
                return await RunProcessAsync(args, ct);
            }
            finally
            {
                _ = _gate.Release();
            }
        }

        private async Task<string> RunProcessAsync(string[] args, CancellationToken ct)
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

                if (p.ExitCode == 0)
                {
                    return await stdout;
                }

                string error = await stderr;
                string message = $"yt-dlp 失敗（{p.ExitCode}）：{error}";
                throw IsBlocked(error)
                    ? new YtDlpBlockedException(message)
                    : new InvalidOperationException(message);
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