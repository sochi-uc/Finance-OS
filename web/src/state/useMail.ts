import { useCallback, useEffect, useState } from 'react'
import { api } from '../api/client'
import type { MailView } from '../api/types'
import { BANKING_EVENT } from './usePortfolio'

/** The Gmail link. While a check runs it re-reads every two seconds, so the count moves; otherwise only when bank data changes. */
export function useMail() {
  const [view, setView] = useState<MailView | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = useCallback((signal?: AbortSignal) => {
    return api.mail(signal).then(
      (v) => {
        setView(v)
        setError(null)
      },
      (e: Error) => {
        if (e.name !== 'AbortError') setError(e.message)
      },
    )
  }, [])

  useEffect(() => {
    const c = new AbortController()
    void load(c.signal)
    const on = () => void load(c.signal)
    window.addEventListener(BANKING_EVENT, on)
    return () => {
      c.abort()
      window.removeEventListener(BANKING_EVENT, on)
    }
  }, [load])

  const running = !!view?.mail.progress
  useEffect(() => {
    if (!running) return
    const t = setInterval(() => document.visibilityState === 'visible' && void load(), 2000)
    return () => clearInterval(t)
  }, [running, load])

  return { view, setView, error, load }
}
