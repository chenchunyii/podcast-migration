namespace Podcast.Data.Enums
{
    /// <summary>
    /// 集數逐字稿的處理狀態，記在 episodes.subtitle_status（以字串儲存）。
    /// 集數由 YouTube 影片建立；「有沒有音檔」另外看 audio_url 是否為 NULL，與此狀態無關。
    /// 暫時性失敗不改狀態，只累加 subtitle_attempts、記錄 subtitle_error；超過上限才改為 Failed。
    /// </summary>
    public enum SubtitleStatus
    {
        /// <summary>
        /// 剛從 YouTube 建立，等待字幕出現（default 值）。
        /// 抓到字幕 → Fetched；pub_date 超過 3 天仍無字幕 → NeedsTranscription。
        /// </summary>
        WaitingSubtitle = 0,

        /// <summary>
        /// 逐字稿已寫入 segments，transcript_source 必須有值。
        /// </summary>
        Fetched = 1,

        /// <summary>
        /// YouTube 沒有字幕，等待轉錄；audio_url 有值才會被認領 → Transcribing。
        /// </summary>
        NeedsTranscription = 2,

        /// <summary>
        /// 轉錄中（API 優先、MSI 本機備援），subtitle_updated_at 記錄開始時間。
        /// 成功 → Fetched；失敗或逾時 → 退回 NeedsTranscription。
        /// </summary>
        Transcribing = 3,

        /// <summary>
        /// 重試次數超過上限，需要人工處理。
        /// </summary>
        Failed = 4,
    }
}
