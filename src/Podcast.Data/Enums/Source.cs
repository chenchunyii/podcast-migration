namespace Podcast.Data.Enums
{
    /// <summary>
    /// 逐字稿的產生方式，記在 episodes.transcript_source（以字串儲存）。
    /// </summary>
    public enum Source
    {
        None = 0,
        /// <summary>
        /// YouTube 自動產生字幕（yt-dlp 抓取）
        /// </summary>
        YouTube = 1,
        /// <summary>
        /// 雲端轉錄 API（Groq、Gemini 等），模型記在 transcript_model
        /// </summary>
        Api = 2,
        /// <summary>
        /// 自架模型在本機轉錄（例如 MSI 上跑 Whisper）
        /// </summary>
        Local = 3,
    }
}
