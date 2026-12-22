import { Link, useSearchParams } from 'react-router'
import { fetchEpisodes } from '../api/client'
import { useAsync } from '../hooks/useAsync'
import { formatDuration, formatTaipeiDate } from '../lib/time'

const PAGE_SIZE = 20

export function EpisodeListPage() {
  // 頁碼放在網址（?page=2），重新整理、上一頁、分享連結都能停在同一頁，不用另外管 state
  const [params, setParams] = useSearchParams()
  const page = Math.max(1, Number(params.get('page')) || 1)
  const state = useAsync(`episodes:${page}`, (signal) => fetchEpisodes(page, PAGE_SIZE, signal))

  if (state.status === 'loading') return <p className="muted">載入中…</p>
  if (state.status === 'error') return <p className="error">載入失敗：{state.error.message}</p>

  const { items } = state.data
  const totalPages = Math.max(1, state.data.totalPages)
  const go = (p: number) => {
    setParams(p === 1 ? {} : { page: String(p) })
    window.scrollTo({ top: 0 })
  }

  return (
    <>
      <ul className="episode-list">
        {items.map((ep) => (
          <li key={ep.id}>
            <Link to={`/episode/${ep.id}`}>
              <span className="ep-no">{ep.episodeNumber != null ? `EP${ep.episodeNumber}` : '—'}</span>
              <span className="title">{ep.title}</span>
              <span className="meta">
                {formatTaipeiDate(ep.pubDate)} · {formatDuration(ep.durationSec)}
                {!ep.hasTranscript && ' · 尚無逐字稿'}
              </span>
            </Link>
          </li>
        ))}
      </ul>
      <nav className="pager" aria-label="分頁">
        <button type="button" disabled={page <= 1} onClick={() => go(page - 1)}>
          ← 較新
        </button>
        <span className="muted">
          第 {page} / {totalPages} 頁
        </span>
        <button type="button" disabled={page >= totalPages} onClick={() => go(page + 1)}>
          較舊 →
        </button>
      </nav>
    </>
  )
}
