import { useCallback, useEffect, useState } from 'react'
import { api } from '../../api/client'
import type { Repayment } from '../../api/types'
import { BANKING_EVENT } from '../../state/usePortfolio'

/** Everyone who owes you, still owed first. Null until it has loaded. */
export function useRepayments() {
  const [list, setList] = useState<Repayment[] | null>(null)
  const load = useCallback((signal?: AbortSignal) => api.repayments(signal).then(setList, () => {}), [])
  useEffect(() => {
    const c = new AbortController()
    const on = () => void load(c.signal)
    on()
    window.addEventListener(BANKING_EVENT, on)
    return () => {
      c.abort()
      window.removeEventListener(BANKING_EVENT, on)
    }
  }, [load])
  return { list, reload: load }
}

export const stillOwed = (list: Repayment[] | null) => (list ?? []).filter((r) => !r.paidOn)
export const owedTotal = (list: Repayment[] | null) => stillOwed(list).filter((r) => r.currency === 'NGN').reduce((s, r) => s + r.amount, 0)
