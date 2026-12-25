namespace Podcast.Worker.YtDlp
{
    /// <summary>
    /// 被 YouTube 限流（429）或要求登入驗證。問題出在我們的連線，不是某一支影片，
    /// 呼叫端應該停止這一輪，而不是繼續試下一支。
    /// </summary>
    public class YtDlpBlockedException(string message) : Exception(message);
}
