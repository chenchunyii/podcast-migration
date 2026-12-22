import type { Segment } from '../api/types'

/**
 * 找出「目前播放時間」對應的段落 index，找不到回傳 -1。
 *
 * 演算法：二分搜尋，找「startMs <= t 的最後一段」，O(log n)。
 * 一集 1～2 小時大約有上千段，timeupdate 每秒觸發約 4 次，線性掃描也跑得動，
 * 但二分搜尋不論集數多長都一樣快，比較省電。前提是 segments 已依 startMs 排序。
 *
 * 邊界規則：
 * - t 在第一段開始之前 → -1（不高亮）。
 * - t 落在兩段之間的空白（前一段已 endMs、下一段還沒開始）→ 仍高亮前一段，
 *   避免高亮閃爍，讀者也比較容易知道「現在講到哪」。
 * - t 超過最後一段的 endMs → -1。
 */
export function findActiveSegment(segments: Segment[], t: number): number {
  let lo = 0
  let hi = segments.length - 1
  let ans = -1
  while (lo <= hi) {
    const mid = (lo + hi) >> 1
    if (segments[mid].startMs <= t) {
      ans = mid
      lo = mid + 1
    } else {
      hi = mid - 1
    }
  }
  if (ans === -1) return -1 // 空陣列，或 t 在第一段之前
  if (ans === segments.length - 1 && t >= segments[ans].endMs) return -1
  return ans
}
