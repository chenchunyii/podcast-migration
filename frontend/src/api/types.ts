// API 回傳的資料型別。
// 對應 repo 的 docs/api.md（API 規格）。規格有變動時只需要改這個檔案和 client.ts，頁面元件不用動。

export interface EpisodeSummary {
  id: number
  episodeNumber: number | null
  title: string
  /** UTC 時間的 ISO 8601 字串 */
  pubDate: string
  durationSec: number
  /** 是否有逐字稿可看 */
  hasTranscript: boolean
}

export interface Segment {
  id: number
  startMs: number
  endMs: number
  text: string
}

export interface EpisodeDetail extends EpisodeSummary {
  audioUrl: string
  /** 字幕與音檔的時間差（毫秒），跳播與高亮時都要算進去 */
  offsetMs: number
  /** 依 startMs 由小到大排序 */
  segments: Segment[]
}

export interface PagedResult<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

/** RFC 9457 錯誤格式。前端只依賴 status 與 title。 */
export interface ProblemDetails {
  status: number
  title: string
  detail?: string
}
