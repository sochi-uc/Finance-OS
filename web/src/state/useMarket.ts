import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { api } from '../api/client'
import type { Market, MarketData, NewsFeed, Quote } from '../api/types'

/** Window event fired when the server has refreshed prices or headlines. */
export const MARKET_EVENT = 'fos:market'

export interface MarketState {
  market: MarketData | null
  news: NewsFeed | null
  failed: boolean
  refreshing: boolean
  /** Asks the server to check every feed now. Resolves false when it already did within the last minute. */
  refresh: () => Promise<boolean>
  quote: (ticker: string, market?: Market) => Quote | undefined
}

/**
 * Prices and headlines. The server fetches them on its own schedule and says "market" on the live stream when
 * something is new, so this hook never polls. It also re-reads when the tab comes back after a while, because
 * phones drop the stream in the background.
 */
export function useMarket(version: number | undefined): MarketState {
  const [market, setMarket] = useState<MarketData | null>(null)
  const [news, setNews] = useState<NewsFeed | null>(null)
  const [failed, setFailed] = useState(false)
  const [refreshing, setRefreshing] = useState(false)
  const ctrl = useRef<AbortController | null>(null)
  const loadedAt = useRef(0)

  const load = useCallback(async () => {
    ctrl.current?.abort()
    const c = new AbortController()
    ctrl.current = c
    try {
      const [m, n] = await Promise.all([api.market(c.signal), api.news(c.signal)])
      if (c.signal.aborted) return
      setMarket(m)
      setNews(n)
      setFailed(false)
      loadedAt.current = Date.now()
    } catch (err) {
      if ((err as Error).name !== 'AbortError') setFailed(true)
    }
  }, [])

  // The portfolio version changes when a name is added or removed, which changes whose prices and news to show.
  useEffect(() => {
    if (version === undefined) return
    void load()
    return () => ctrl.current?.abort()
  }, [load, version])

  useEffect(() => {
    const on = () => {
      setRefreshing(false)
      void load()
    }
    const back = () => {
      if (document.visibilityState === 'visible' && loadedAt.current && Date.now() - loadedAt.current > 5 * 60_000) void load()
    }
    window.addEventListener(MARKET_EVENT, on)
    document.addEventListener('visibilitychange', back)
    return () => {
      window.removeEventListener(MARKET_EVENT, on)
      document.removeEventListener('visibilitychange', back)
    }
  }, [load])

  // If the stream is down the "market" event never comes: stop the spinner and read what there is.
  useEffect(() => {
    if (!refreshing) return
    const t = setTimeout(() => {
      setRefreshing(false)
      void load()
    }, 45_000)
    return () => clearTimeout(t)
  }, [refreshing, load])

  const refresh = useCallback(async () => {
    const { started } = await api.refreshMarket()
    if (started) setRefreshing(true)
    return started
  }, [])

  const quote = useCallback(
    (ticker: string, on?: Market) => market?.quotes.find((q) => q.ticker === ticker && (!on || q.market === on)),
    [market],
  )

  return useMemo(() => ({ market, news, failed, refreshing, refresh, quote }), [market, news, failed, refreshing, refresh, quote])
}
