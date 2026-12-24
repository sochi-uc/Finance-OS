import { useCallback, useEffect, useRef, useState } from 'react'
import { api } from '../api/client'
import type { Account, Cashflow, Reconcile } from '../api/types'
import { BANKING_EVENT } from './usePortfolio'

export type Range = '3m' | '12m' | 'all'

/** First day of the month `months - 1` months before the given ISO date: the start of a trailing window. */
export function windowStart(lastOn: string | null, range: Range): string | undefined {
  if (!lastOn || range === 'all') return undefined
  const [y, m] = lastOn.split('-').map(Number)
  const back = range === '3m' ? 2 : 11
  const d = new Date(Date.UTC(y ?? 2000, (m ?? 1) - 1 - back, 1))
  return d.toISOString().slice(0, 10)
}

/** Just the accounts, for pages that show the cards without the statement analysis. Null while loading or if they failed. */
export function useAccounts(): Account[] | null {
  const [accounts, setAccounts] = useState<Account[] | null>(null)
  useEffect(() => {
    let c = new AbortController()
    const load = () => {
      c.abort()
      c = new AbortController()
      api.accounts(c.signal).then(setAccounts, () => {})
    }
    load()
    window.addEventListener(BANKING_EVENT, load)
    return () => {
      c.abort()
      window.removeEventListener(BANKING_EVENT, load)
    }
  }, [])
  return accounts
}

/**
 * Server-side read models for the Money view: accounts, the cashflow analysis and the reconcile report.
 * Refetches when bank data changes anywhere (SSE "banking", relayed as a window event) and after every
 * mutation made here. A newer load cancels an older one, so a slow reply can never overwrite a fresh one.
 */
export function useMoney(accountId: string | 'all', range: Range) {
  const [accounts, setAccounts] = useState<Account[] | null>(null)
  const [cashflow, setCashflow] = useState<Cashflow | null>(null)
  const [reconcile, setReconcile] = useState<Reconcile | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [stamp, setStamp] = useState(0) // bumps on every change, so dependent lists (transactions) refetch too
  const ctrl = useRef<AbortController | null>(null)

  const load = useCallback(async () => {
    ctrl.current?.abort()
    const c = new AbortController()
    ctrl.current = c
    try {
      const list = await api.accounts(c.signal)
      const scoped = accountId === 'all' ? list : list.filter((a) => a.id === accountId)
      const lastOn = scoped.map((a) => a.lastOn).filter((d): d is string => !!d).sort().at(-1) ?? null
      const [flow, rec] = await Promise.all([
        api.cashflow({ account: accountId === 'all' ? undefined : accountId, from: windowStart(lastOn, range) }, c.signal),
        api.reconcile(c.signal),
      ])
      if (c.signal.aborted) return
      setAccounts(list)
      setCashflow(flow)
      setReconcile(rec)
      setError(null)
      setStamp((s) => s + 1)
    } catch (err) {
      if ((err as Error).name !== 'AbortError') setError((err as Error).message)
    }
  }, [accountId, range])

  useEffect(() => {
    void load()
    return () => ctrl.current?.abort()
  }, [load])

  useEffect(() => {
    const on = () => void load()
    window.addEventListener(BANKING_EVENT, on)
    return () => window.removeEventListener(BANKING_EVENT, on)
  }, [load])

  return { accounts, cashflow, reconcile, error, stamp, reload: load }
}
