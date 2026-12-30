import { useCallback, useEffect, useRef, useState } from 'react'
import { api, ApiError } from '../api/client'
import type { Dashboard } from '../api/types'
import { MARKET_EVENT } from './useMarket'

/** Window event fired when bank data changes anywhere; one SSE connection serves every view. */
export const BANKING_EVENT = 'fos:banking'
/** Window event fired when notices were seen or put away, here or on another device. */
export const NOTICES_EVENT = 'fos:notices'

const FIRST_RETRY = 3_000

export type LiveStatus = 'connecting' | 'live' | 'offline'

/**
 * Server-authoritative portfolio state. Every mutation returns the full fresh dashboard, so the UI
 * never computes balances itself (money logic lives in one place: the domain). Other tabs and API-key
 * agents trigger a Server-Sent Events "change"; we refetch only if the version actually moved.
 */
export function usePortfolio(onError: (message: string) => void) {
  const [data, setData] = useState<Dashboard | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [live, setLive] = useState<LiveStatus>('connecting')
  const version = useRef(-1)
  const onErrorRef = useRef(onError)
  onErrorRef.current = onError

  const accept = useCallback((d: Dashboard) => {
    if (d.version < version.current) return // stale reply
    version.current = d.version
    setData(d)
  }, [])

  const reload = useCallback(
    async (signal?: AbortSignal): Promise<boolean> => {
      try {
        const d = await api.portfolio(signal)
        version.current = -1
        accept(d)
        setError(null)
        return true
      } catch (err) {
        if ((err as Error).name !== 'AbortError') setError((err as Error).message)
        return false
      }
    },
    [accept],
  )

  useEffect(() => {
    const ctrl = new AbortController()
    void reload(ctrl.signal)
    return () => ctrl.abort()
  }, [reload])

  // Live sync. EventSource reconnects after a dropped line, but gives up for good when the server refuses it, and a
  // phone kills it without a word while the app is in the background. So it is opened again after a pause, when the
  // app comes back, and when the network does; and whatever changed meanwhile is read once it is up.
  useEffect(() => {
    let es: EventSource | null = null
    let retry: ReturnType<typeof setTimeout> | undefined
    let wait = FIRST_RETRY
    let missed = false
    let hiddenAt = 0

    const open = () => {
      clearTimeout(retry)
      es?.close()
      const s = new EventSource('/api/stream')
      es = s
      s.addEventListener('ready', () => {
        setLive('live')
        wait = FIRST_RETRY
        if (missed) {
          void reload()
          window.dispatchEvent(new Event(BANKING_EVENT))
        }
        missed = false
      })
      s.addEventListener('change', (e) => {
        const v = Number((e as MessageEvent<string>).data)
        if (Number.isFinite(v) && v !== version.current) void reload()
      })
      // Statements imported or re-categorised (here, in another tab, or by an agent): the Money view listens.
      // The plan follows them too: a dividend that arrives is this month's dividend income.
      s.addEventListener('banking', () => {
        window.dispatchEvent(new Event(BANKING_EVENT))
        void reload()
      })
      s.addEventListener('notices', () => window.dispatchEvent(new Event(NOTICES_EVENT)))
      // The server refreshed prices or headlines by itself.
      s.addEventListener('market', () => window.dispatchEvent(new Event(MARKET_EVENT)))
      s.onerror = () => {
        missed = true
        const gaveUp = s.readyState === EventSource.CLOSED
        setLive(gaveUp || !navigator.onLine ? 'offline' : 'connecting')
        if (!gaveUp) return
        clearTimeout(retry)
        retry = setTimeout(open, wait)
        wait = Math.min(wait * 2, 60_000)
      }
    }
    const again = () => {
      missed = true
      setLive('connecting')
      wait = FIRST_RETRY
      open()
    }
    const onShow = () => {
      if (document.visibilityState === 'hidden') hiddenAt = Date.now()
      else if (es?.readyState === EventSource.CLOSED || (hiddenAt && Date.now() - hiddenAt > 30_000)) again()
    }
    const onOffline = () => {
      missed = true
      setLive('offline')
    }

    open()
    document.addEventListener('visibilitychange', onShow)
    window.addEventListener('online', again)
    window.addEventListener('offline', onOffline)
    return () => {
      clearTimeout(retry)
      es?.close()
      document.removeEventListener('visibilitychange', onShow)
      window.removeEventListener('online', again)
      window.removeEventListener('offline', onOffline)
    }
  }, [reload])

  /** Runs a mutation. Returns true on success; errors are surfaced via onError (field errors rethrown). */
  const run = useCallback(
    async (mutation: () => Promise<Dashboard>, opts: { rethrowValidation?: boolean } = {}): Promise<boolean> => {
      try {
        accept(await mutation())
        return true
      } catch (err) {
        if (err instanceof ApiError && err.status === 409) {
          onErrorRef.current(err.message)
          void reload()
          return false
        }
        if (opts.rethrowValidation && err instanceof ApiError && err.status === 400) throw err
        onErrorRef.current((err as Error).message)
        return false
      }
    },
    [accept, reload],
  )

  return { data, error, live, reload, run }
}
