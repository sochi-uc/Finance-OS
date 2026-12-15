import type { AccountKind, Currency, SpendCategory } from '../../api/types'
import { money } from '../../lib/format'

/** Words a person would use, in the order the category picker shows them. */
export const CATEGORY: Record<SpendCategory, string> = {
  food: 'Food',
  shopping: 'Shopping',
  transport: 'Transport',
  airtime: 'Airtime and data',
  bills: 'Bills and subscriptions',
  school: 'School',
  giving: 'Giving',
  cash: 'Cash and agents',
  transfer: 'Transfers',
  investing: 'Investing',
  fees: 'Bank charges',
  other: 'Other',
  income: 'Income',
  dividends: 'Dividends',
  refund: 'Refunds',
  self: 'Between my accounts',
}

export const CATEGORY_KEYS = Object.keys(CATEGORY) as SpendCategory[]

/** One hue per spending group; greys for the "not really spending" ones so colour still means something. */
export const CATEGORY_COLOR: Partial<Record<SpendCategory, string>> = {
  food: 'var(--cat-3)',
  shopping: 'var(--cat-1)',
  transport: 'var(--cat-4)',
  bills: 'var(--loss)',
  investing: 'var(--cat-2)',
  income: 'var(--gain)',
}

export const KIND: Record<AccountKind, string> = { bank: 'Bank account', wallet: 'Wallet', broker: 'Broker', card: 'Card' }

export const CADENCE = { weekly: 'Every week', fortnightly: 'Every two weeks', monthly: 'Every month', quarterly: 'Every quarter' } as const

const dmy = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short', year: 'numeric' })
const dm = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short' })
const my = new Intl.DateTimeFormat(undefined, { month: 'short', year: 'numeric' })

/** Server dates are calendar days ("2026-11-03"); build them locally so no time zone can shift the day. */
function local(iso: string): Date {
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
  return new Date(y ?? 2000, (m ?? 1) - 1, d ?? 1)
}

export const fullDate = (iso: string) => dmy.format(local(iso))
export const shortDate = (iso: string) => dm.format(local(iso))
export const monthYear = (iso: string) => my.format(local(iso.length === 7 ? `${iso}-01` : iso))

export const amount = (v: number, ccy: Currency) => money(Math.abs(v), ccy)
export const signedAmount = (v: number, ccy: Currency) => (v > 0 ? '+' : v < 0 ? '−' : '') + money(Math.abs(v), ccy)
