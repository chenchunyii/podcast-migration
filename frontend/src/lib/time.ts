// 時間相關的純函式。資料庫一律存 UTC，顯示時才轉成台北時間。

const dateFmt = new Intl.DateTimeFormat('zh-TW', {
  timeZone: 'Asia/Taipei',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
})

/**
 * 解析 API 給的 UTC 時間字串。
 * 規格（docs/api.md）保證結尾帶 Z，這裡是防呆：EF Core 從 MySQL 讀出的 DateTime 是 Kind=Unspecified，
 * 後端漏處理時 System.Text.Json 會輸出不帶 Z 的 "2026-12-01T10:00:00"，
 * JS 會把它當成「瀏覽器本地時間」，台北會差 8 小時。所以沒有時區標記時一律補上 Z。
 */
export function parseUtc(iso: string): Date {
  const hasZone = /(Z|[+-]\d{2}:?\d{2})$/i.test(iso)
  return new Date(hasZone ? iso : `${iso}Z`)
}

/** 2026/12/14 */
export function formatTaipeiDate(iso: string): string {
  return dateFmt.format(parseUtc(iso))
}

/** 毫秒 → 1:02:03 或 02:03 */
export function formatClock(ms: number): string {
  const total = Math.max(0, Math.floor(ms / 1000))
  const h = Math.floor(total / 3600)
  const m = Math.floor((total % 3600) / 60)
  const s = total % 60
  const mm = String(m).padStart(2, '0')
  const ss = String(s).padStart(2, '0')
  return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`
}

/** 秒 → 「1 小時 5 分」或「42 分」 */
export function formatDuration(sec: number): string {
  const h = Math.floor(sec / 3600)
  const m = Math.round((sec % 3600) / 60)
  return h > 0 ? `${h} 小時 ${m} 分` : `${m} 分`
}
