import { useEffect, useEffectEvent, useState } from 'react'

export type AsyncState<T> =
  | { status: 'loading' }
  | { status: 'success'; data: T }
  | { status: 'error'; error: Error }

type Settled<T> = { key: string } & ({ status: 'success'; data: T } | { status: 'error'; error: Error })

/**
 * 極簡版的資料抓取 hook（取代 TanStack Query 這類套件）。
 *
 * - key 改變就重抓（例如 `episode:12`、`episodes:page=2`）。
 * - 舊的請求用 AbortController 取消，避免「慢的舊回應蓋掉新回應」的 race condition。
 * - 「載入中」不另外存 state，而是推導出來：手上的結果不是這個 key 的，就是載入中。
 *   這樣 effect 裡不用同步 setState({loading})，少一次多餘的 render。
 * - 狀態用 discriminated union，TypeScript 能保證 success 時一定有 data。
 */
export function useAsync<T>(key: string, fn: (signal: AbortSignal) => Promise<T>): AsyncState<T> {
  const [settled, setSettled] = useState<Settled<T> | null>(null)
  // useEffectEvent：effect 內永遠呼叫到最新的 fn，但 fn 改變本身不會觸發重抓
  const load = useEffectEvent(fn)

  useEffect(() => {
    const ctrl = new AbortController()
    load(ctrl.signal).then(
      (data) => !ctrl.signal.aborted && setSettled({ key, status: 'success', data }),
      (err: unknown) => {
        if (ctrl.signal.aborted) return
        setSettled({ key, status: 'error', error: err instanceof Error ? err : new Error(String(err)) })
      },
    )
    return () => ctrl.abort()
  }, [key])

  if (!settled || settled.key !== key) return { status: 'loading' }
  return settled
}
