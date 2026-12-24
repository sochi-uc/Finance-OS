import type { Holding } from '../api/types'
import type { MarketState } from './useMarket'

export interface DayMove {
  /** Naira gained or lost over the latest session by the names that have a live quote. */
  amount: number
  pct: number
  /** "Today", or the date of the last session when the exchange hasn't traded today. */
  label: string
  covered: number
}

const dateFmt = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short', timeZone: 'UTC' })

/** A session is only "today" on the day it happened: on weekends and holidays the date is shown instead. */
export function sessionLabel(asOf: string): string {
  const d = new Date()
  const today = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
  return asOf.slice(0, 10) === today ? 'Today' : dateFmt.format(new Date(`${asOf.slice(0, 10)}T00:00:00Z`))
}

/** The latest session's move across your positions. Null when none of them has a live quote. */
export function dayMove(holdings: Holding[], fxRate: number, quote: MarketState['quote']): DayMove | null {
  let amount = 0
  let before = 0
  let covered = 0
  let latest = ''
  for (const h of holdings) {
    const q = quote(h.ticker, h.market)
    if (!q) continue
    const rate = h.currency === 'USD' ? fxRate : 1
    amount += h.units * q.change * rate
    before += h.units * (q.price - q.change) * rate
    covered++
    if (q.asOf > latest) latest = q.asOf
  }
  if (!covered) return null
  return { amount, pct: before > 0 ? (amount / before) * 100 : 0, label: sessionLabel(latest), covered }
}
