import { memo, useCallback, useEffect, useRef, useState } from 'react'
import type { Segment } from '../api/types'
import { formatClock } from '../lib/time'

interface Props {
  segments: Segment[]
  activeIndex: number
  onSeek: (segment: Segment) => void
}

/**
 * 逐字稿列表：負責「顯示 + 高亮 + 自動捲動」，不知道 <audio> 的存在。
 * 跳播透過 onSeek 交給父層處理（資料往下傳、事件往上丟）。
 */
export function Transcript({ segments, activeIndex, onSeek }: Props) {
  const listRef = useRef<HTMLOListElement>(null)
  // 使用者自己捲動時暫停自動跟隨，不然一邊讀一邊被拉走很煩
  const [follow, setFollow] = useState(true)

  // useCallback 讓函式參考在 re-render 間保持不變，SegmentRow 的 memo 才有效
  const handleSeek = useCallback(
    (seg: Segment) => {
      setFollow(true)
      onSeek(seg)
    },
    [onSeek],
  )

  // 使用者主動捲動（滑鼠滾輪、觸控、鍵盤）→ 停止跟隨。
  // 不聽 scroll 事件，因為程式呼叫的 scrollIntoView 也會觸發 scroll，分不出是誰捲的。
  useEffect(() => {
    const stop = () => setFollow(false)
    const onKey = (e: KeyboardEvent) => {
      if (['ArrowUp', 'ArrowDown', 'PageUp', 'PageDown', 'Home', 'End'].includes(e.key)) stop()
    }
    window.addEventListener('wheel', stop, { passive: true })
    window.addEventListener('touchmove', stop, { passive: true })
    window.addEventListener('keydown', onKey)
    return () => {
      window.removeEventListener('wheel', stop)
      window.removeEventListener('touchmove', stop)
      window.removeEventListener('keydown', onKey)
    }
  }, [])

  // 目前段落改變時，把它捲到畫面中間
  useEffect(() => {
    if (!follow || activeIndex < 0) return
    const scroll = () => {
      listRef.current
        ?.querySelector(`[data-index="${activeIndex}"]`)
        ?.scrollIntoView({ block: 'center', behavior: 'smooth' })
    }
    // 分頁在背景時不捲動（看不到，白做工），切回來時再補捲一次
    if (!document.hidden) scroll()
    const onVisible = () => !document.hidden && scroll()
    document.addEventListener('visibilitychange', onVisible)
    return () => document.removeEventListener('visibilitychange', onVisible)
  }, [activeIndex, follow])

  if (segments.length === 0) {
    return <p className="muted">這一集還沒有逐字稿。</p>
  }

  return (
    <>
      <ol className="transcript" ref={listRef}>
        {segments.map((s, i) => (
          <SegmentRow
            key={s.id}
            index={i}
            segment={s}
            active={i === activeIndex}
            onSeek={handleSeek}
          />
        ))}
      </ol>
      {!follow && activeIndex >= 0 && (
        <button type="button" className="follow-btn" onClick={() => setFollow(true)}>
          ↓ 回到目前段落
        </button>
      )}
    </>
  )
}

interface RowProps {
  index: number
  segment: Segment
  active: boolean
  onSeek: (segment: Segment) => void
}

/**
 * 用 memo 包起來：高亮換段時，上千列裡只有「舊的高亮列」和「新的高亮列」兩列的 active 改變，
 * 其餘列的 props 沒變就跳過 render。
 */
const SegmentRow = memo(function SegmentRow({ index, segment, active, onSeek }: RowProps) {
  return (
    <li data-index={index} className={active ? 'segment active' : 'segment'} aria-current={active || undefined}>
      <button type="button" className="ts" onClick={() => onSeek(segment)} title="從這裡播放">
        {formatClock(segment.startMs)}
      </button>
      <span className="text">{segment.text}</span>
    </li>
  )
})
