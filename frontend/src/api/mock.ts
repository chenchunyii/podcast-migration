// 開發用假資料（npm run dev:mock）。只會被 client.ts 動態載入，不會進正式 build。
import { ApiError } from './client'
import type { EpisodeDetail, EpisodeSummary, PagedResult } from './types'

const TOTAL = 47
const MOCK_AUDIO_SEC = 300 // 假音檔長度：5 分鐘
const SEGMENT_MS = 3000

const delay = (ms: number) => new Promise((r) => setTimeout(r, ms))

function summary(id: number): EpisodeSummary {
  const n = TOTAL - id + 1 // id 越大越新
  const pub = new Date(Date.UTC(2026, 11, 13, 22, 0, 0) - (TOTAL - id) * 3.5 * 86400_000)
  return {
    id,
    episodeNumber: n % 9 === 0 ? null : 320 + id, // 偶爾模擬「標題解析不到集數」
    title: n % 9 === 0 ? `特別企劃：年度回顧（假資料 #${id}）` : `EP${320 + id} 假資料標題，用來測試列表排版與長標題換行的效果`,
    pubDate: pub.toISOString(),
    durationSec: 3000 + ((id * 137) % 2400),
    hasTranscript: id % 7 !== 0, // 偶爾模擬「沒有逐字稿」
  }
}

export async function mockEpisodes(page: number, pageSize: number): Promise<PagedResult<EpisodeSummary>> {
  await delay(200)
  const start = (page - 1) * pageSize
  const ids = Array.from({ length: TOTAL }, (_, i) => TOTAL - i).slice(start, start + pageSize)
  return { items: ids.map(summary), page, pageSize, totalCount: TOTAL, totalPages: Math.ceil(TOTAL / pageSize) }
}

const sentences = [
  '大家好，歡迎收聽今天的節目。',
  '今天我們要聊的主題，其實最近討論度蠻高的。',
  '先講結論，我覺得這件事情沒有大家想得那麼簡單。',
  '你可以想像一下，如果今天換成是你，你會怎麼做？',
  '這邊補充一個數據，大概是去年同期的兩倍左右。',
  '所以重點其實不在於結果，而是在於過程。',
  '好，那我們先進一段廣告，回來之後繼續。',
  '剛剛有聽眾在留言問到一個很好的問題。',
]

let audioUrl: string | null = null

/** 產生一段 5 分鐘的無聲 WAV（8 kHz、8-bit），讓 <audio> 有東西可以播放和跳轉，不需要網路。 */
function silentWavUrl(): string {
  if (audioUrl) return audioUrl
  const rate = 8000
  const n = rate * MOCK_AUDIO_SEC
  const buf = new ArrayBuffer(44 + n)
  const v = new DataView(buf)
  const str = (o: number, s: string) => [...s].forEach((c, i) => v.setUint8(o + i, c.charCodeAt(0)))
  str(0, 'RIFF'); v.setUint32(4, 36 + n, true); str(8, 'WAVE')
  str(12, 'fmt '); v.setUint32(16, 16, true); v.setUint16(20, 1, true); v.setUint16(22, 1, true)
  v.setUint32(24, rate, true); v.setUint32(28, rate, true); v.setUint16(32, 1, true); v.setUint16(34, 8, true)
  str(36, 'data'); v.setUint32(40, n, true)
  new Uint8Array(buf, 44).fill(128) // 8-bit PCM 的靜音值是 128
  audioUrl = URL.createObjectURL(new Blob([buf], { type: 'audio/wav' }))
  return audioUrl
}

export async function mockEpisode(id: number): Promise<EpisodeDetail> {
  await delay(200)
  if (id < 1 || id > TOTAL) throw new ApiError(404, '404 Not Found')
  const count = summary(id).hasTranscript ? (MOCK_AUDIO_SEC * 1000) / SEGMENT_MS : 0
  return {
    ...summary(id),
    durationSec: MOCK_AUDIO_SEC,
    audioUrl: silentWavUrl(),
    offsetMs: 0,
    segments: Array.from({ length: count }, (_, i) => ({
      id: i + 1,
      startMs: i * SEGMENT_MS,
      // 每 10 段留 1 秒空白，測試「段落之間有空隙」時的高亮行為
      endMs: (i + 1) * SEGMENT_MS - (i % 10 === 9 ? 1000 : 0),
      text: `${sentences[i % sentences.length]}（第 ${i + 1} 段）`,
    })),
  }
}
