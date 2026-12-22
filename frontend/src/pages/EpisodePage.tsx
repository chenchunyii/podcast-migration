import { useCallback, useEffect, useRef } from 'react'
import { Link, useParams } from 'react-router'
import { ApiError, fetchEpisode } from '../api/client'
import type { EpisodeDetail, Segment } from '../api/types'
import { Transcript } from '../components/Transcript'
import { useActiveSegment } from '../hooks/useActiveSegment'
import { useAsync } from '../hooks/useAsync'
import { formatDuration, formatTaipeiDate } from '../lib/time'

export function EpisodePage() {
  const id = Number(useParams().id)
  const state = useAsync(`episode:${id}`, (signal) => fetchEpisode(id, signal))

  if (!Number.isInteger(id) || id <= 0) return <NotFound />
  if (state.status === 'loading') return <p className="muted">載入中…</p>
  if (state.status === 'error') {
    if (state.error instanceof ApiError && state.error.status === 404) return <NotFound />
    return <p className="error">載入失敗：{state.error.message}</p>
  }
  // key={id}：換集數時整個播放器重新建立，不會殘留上一集的播放狀態
  return <EpisodeView key={id} episode={state.data} />
}

function NotFound() {
  return (
    <p className="muted">
      找不到這一集。<Link to="/">回列表</Link>
    </p>
  )
}

/**
 * 集數頁的「狀態擁有者」：持有 <audio> 的 ref，
 * 把「目前段落」往下傳給 Transcript，並提供 onSeek 讓 Transcript 回報點擊。
 */
function EpisodeView({ episode }: { episode: EpisodeDetail }) {
  const audioRef = useRef<HTMLAudioElement>(null)
  const { segments, offsetMs } = episode
  const activeIndex = useActiveSegment(audioRef, segments, offsetMs)

  useEffect(() => {
    document.title = `${episode.title}｜Podcast 逐字稿`
    return () => {
      document.title = 'Podcast 逐字稿'
    }
  }, [episode.title])

  const seek = useCallback(
    (seg: Segment) => {
      const audio = audioRef.current
      if (!audio) return
      // 音檔時間 = 字幕時間 + offset
      audio.currentTime = (seg.startMs + offsetMs) / 1000
      // play() 回傳 Promise；瀏覽器擋自動播放等情況會 reject，忽略即可（使用者可自己按播放）
      audio.play().catch(() => {})
    },
    [offsetMs],
  )

  return (
    <article className="episode">
      <header className="player">
        {/* RSS 標題本身已含「EP360」，這裡不再另外顯示集數 */}
        <h1>{episode.title}</h1>
        <p className="meta">
          {formatTaipeiDate(episode.pubDate)} · {formatDuration(episode.durationSec)}
        </p>
        {/* preload="metadata"：只先抓長度等資訊，不預先下載整個音檔，省流量 */}
        <audio ref={audioRef} src={episode.audioUrl} controls preload="metadata" />
      </header>
      <Transcript segments={segments} activeIndex={activeIndex} onSeek={seek} />
    </article>
  )
}
