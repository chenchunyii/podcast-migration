import { useEffect, useState, type RefObject } from 'react'
import type { Segment } from '../api/types'
import { findActiveSegment } from '../lib/findActiveSegment'

/**
 * 監聽 <audio> 的播放時間，回傳目前應該高亮的段落 index。
 *
 * 設計重點：
 * - 不把 currentTime 本身放進 React state。timeupdate 每秒觸發約 4 次，
 *   如果每次都 setState(currentTime)，整個頁面每秒重新 render 4 次。
 *   這裡只在「段落 index 改變」時才 setState（React 對相同值會跳過 render），
 *   平均好幾秒才 render 一次，省 CPU 也省電。
 * - 不用 requestAnimationFrame 輪詢：rAF 每秒 60 次，高亮會更即時，但對逐字稿來說 250ms 的誤差感覺不出來，不值得多耗電。
 * - 除了 timeupdate，也聽 seeked：暫停狀態下拖動進度條時 timeupdate 不一定會觸發。
 */
export function useActiveSegment(
  audioRef: RefObject<HTMLAudioElement | null>,
  segments: Segment[],
  offsetMs: number,
): number {
  const [active, setActive] = useState(-1)

  useEffect(() => {
    const audio = audioRef.current
    if (!audio) return
    const update = () => {
      // 字幕時間 = 音檔時間 - offset（跳播時則是反過來加上 offset）
      const t = audio.currentTime * 1000 - offsetMs
      setActive(findActiveSegment(segments, t))
    }
    update()
    audio.addEventListener('timeupdate', update)
    audio.addEventListener('seeked', update)
    return () => {
      audio.removeEventListener('timeupdate', update)
      audio.removeEventListener('seeked', update)
    }
  }, [audioRef, segments, offsetMs])

  return active
}
