import { useCallback, useEffect, useRef, useState } from 'react'
import { api } from '../api/client'
import type { Notices } from '../api/types'
import { MARKET_EVENT } from './useMarket'
import { BANKING_EVENT, NOTICES_EVENT } from './usePortfolio'

/**
 * The notice centre. The server works the notices out from what it knows now, so they are read again whenever that
 * changes, and when the app comes back after a while, because "in 3 days" goes stale. One that turns up while you are
 * looking is said out loud with `announce`.
 */
export function useNotices(version: number | undefined, announce: (title: string) => void): Notices | null {
  const [notices, setNotices] = useState<Notices | null>(null)
  const known = useRef<Set<string> | null>(null)
  const readAt = useRef(0)
  const ctrl = useRef<AbortController | null>(null)
  const say = useRef(announce)
  say.current = announce

  const reload = useCallback(async () => {
    ctrl.current?.abort()
    const c = new AbortController()
    ctrl.current = c
    try {
      const n = await api.notices(c.signal)
      if (c.signal.aborted) return
      const all = n.groups.flatMap((g) => g.items)
      const before = known.current
      const fresh = before ? all.filter((i) => i.new && i.priority < 3 && !before.has(i.key)) : []
      known.current = new Set([...(before ?? []), ...all.map((i) => i.key)])
      readAt.current = Date.now()
      setNotices(n)
      if (fresh.length === 1) say.current(fresh[0]!.title)
      else if (fresh.length > 1) say.current(`${fresh.length} new notifications`)
    } catch {
      // The last ones stay up; the next event or visit reads them again.
    }
  }, [])

  useEffect(() => {
    if (version === undefined) return
    void reload()
  }, [reload, version])

  useEffect(() => {
    const on = () => void reload()
    const back = () => {
      if (document.visibilityState === 'visible' && readAt.current && Date.now() - readAt.current > 10 * 60_000) void reload()
    }
    for (const e of [BANKING_EVENT, MARKET_EVENT, NOTICES_EVENT]) window.addEventListener(e, on)
    document.addEventListener('visibilitychange', back)
    const hourly = setInterval(back, 60 * 60_000)
    return () => {
      for (const e of [BANKING_EVENT, MARKET_EVENT, NOTICES_EVENT]) window.removeEventListener(e, on)
      document.removeEventListener('visibilitychange', back)
      clearInterval(hourly)
      ctrl.current?.abort()
    }
  }, [reload])

  // The number on the app's icon, where the phone allows it.
  const unread = notices?.unread ?? 0
  useEffect(() => {
    const n = navigator as Navigator & { setAppBadge?: (n: number) => Promise<void>; clearAppBadge?: () => Promise<void> }
    void (unread ? n.setAppBadge?.(unread) : n.clearAppBadge?.())?.catch(() => {})
  }, [unread])

  return notices
}
