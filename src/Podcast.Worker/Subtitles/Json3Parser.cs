using System.Text.Json;
using System.Text.Json.Serialization;

namespace Podcast.Worker.Subtitles
{
    /// <summary>解析後的一段字幕。不直接用 Segment entity，讓 parser 不依賴資料庫。</summary>
    public sealed record SubtitleLine(int StartMs, int EndMs, string Text);

    /// <summary>
    /// 解析 YouTube 的 json3 字幕。純函式：不碰資料庫與網路，也不負責開檔。
    /// </summary>
    public static class Json3Parser
    {
        /// <summary>
        /// 一個 event 對應一段字幕，略過沒有文字的 event。
        /// </summary>
        /// <exception cref="JsonException">內容不是合法的 JSON，或欄位型別不符。</exception>
        /// <exception cref="FormatException">解析不出任何一段字幕。</exception>
        public static async Task<IReadOnlyList<SubtitleLine>> ParseAsync(Stream json, CancellationToken ct)
        {
            Json3Document? doc = await JsonSerializer.DeserializeAsync<Json3Document>(json, cancellationToken: ct);

            List<SubtitleLine> lines = [];
            foreach (Json3Event ev in doc?.Events ?? [])
            {
                // 沒有 segs 的 event 會得到空字串，跟空白 event 一起略過
                // 字幕內的換行只是為了畫面排版，逐字稿不需要，改成空白
                string text = string.Concat((ev.Segs ?? []).Select(static s => s.Utf8))
                    .ReplaceLineEndings(" ")
                    .Trim();
                if (text.Length == 0)
                {
                    continue;
                }

                lines.Add(new SubtitleLine(ev.StartMs, ev.StartMs + ev.DurationMs, text));
            }

            // 有檔案卻沒有內容，多半是 YouTube 改了格式。要當成失敗，否則集數會被標成 Fetched 卻沒有逐字稿
            return lines.Count > 0
                ? lines
                : throw new FormatException("json3 字幕解析不出任何內容");
        }

        // 只宣告用得到的欄位，其餘欄位 System.Text.Json 會自動忽略
        private sealed record Json3Document(
            [property: JsonPropertyName("events")] List<Json3Event>? Events);

        private sealed record Json3Event(
            [property: JsonPropertyName("tStartMs")] int StartMs,
            [property: JsonPropertyName("dDurationMs")] int DurationMs,
            [property: JsonPropertyName("segs")] List<Json3Seg>? Segs);

        private sealed record Json3Seg(
            [property: JsonPropertyName("utf8")] string? Utf8);
    }
}
