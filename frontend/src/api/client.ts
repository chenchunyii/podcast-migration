import type { EpisodeDetail, EpisodeSummary, PagedResult, ProblemDetails } from './types'

// 所有對後端的呼叫都集中在這裡，頁面元件只依賴這兩個函式。
// VITE_USE_MOCK=true 時改用假資料；用動態 import，正式 build 不會把 mock 打包進去。
const useMock = import.meta.env.VITE_USE_MOCK === 'true'

export class ApiError extends Error {
  readonly status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const res = await fetch(path, { signal, headers: { Accept: 'application/json' } })
  if (!res.ok) {
    // 後端錯誤是 ProblemDetails（application/problem+json）；nginx 502 之類則不是 JSON
    let title = res.statusText
    if (res.headers.get('Content-Type')?.includes('json')) {
      title = ((await res.json()) as ProblemDetails).title ?? title
    }
    throw new ApiError(res.status, `${res.status} ${title}`)
  }
  return (await res.json()) as T
}

export async function fetchEpisodes(
  page: number,
  pageSize: number,
  signal?: AbortSignal,
): Promise<PagedResult<EpisodeSummary>> {
  if (useMock) return (await import('./mock')).mockEpisodes(page, pageSize)
  const qs = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  return getJson(`/api/episodes?${qs}`, signal)
}

export async function fetchEpisode(id: number, signal?: AbortSignal): Promise<EpisodeDetail> {
  if (useMock) return (await import('./mock')).mockEpisode(id)
  const ep = await getJson<EpisodeDetail>(`/api/episodes/${id}`, signal)
  // 防呆：高亮用二分搜尋，前提是 segments 依 startMs 排序。
  ep.segments.sort((a, b) => a.startMs - b.startMs)
  return ep
}
