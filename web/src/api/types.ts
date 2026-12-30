// Mirrors server/src/FinanceOs.Application/Contracts.cs (camelCase JSON).

export type Market = 'NGX' | 'US'
export type Currency = 'NGN' | 'USD'
export type Side = 'buy' | 'sell'
export type BudgetCategory = 'income' | 'fixed' | 'variable' | 'savings' | 'invest'
export type LedgerKind = 'buy' | 'sell' | 'fund-usd' | 'convert-usd' | 'adjustment'

export interface User {
  email: string
  displayName: string
}

export interface Valuation {
  netWorth: number
  cashNgn: number
  ngnCash: number
  usdCash: number
  investmentsNgn: number
  costBasisNgn: number
  liabilities: number
  unrealizedPnl: number
  unrealizedPnlPct: number
  avgUsdCost: number
  usdFunded: number
}

export interface Holding {
  ticker: string
  name: string
  market: Market
  currency: Currency
  units: number
  avgCost: number
  price: number
  marketValue: number
  costBasis: number
  valueNgn: number
  pnl: number
  pnlPct: number
  weightPct: number
  strategy: string
}

export interface AllocationSlice {
  key: 'ngx' | 'us' | 'ngn-cash' | 'usd-cash'
  label: string
  valueNgn: number
  pct: number
}

export interface BudgetLine {
  id: string
  category: BudgetCategory
  item: string
  amount: number
  notes: string
  /** The amount is what the bank really received this month, not what was typed. */
  fromBank: boolean
}

export interface BudgetSummary {
  income: number
  fixed: number
  variable: number
  savings: number
  invest: number
  unallocated: number
  savingsRatePct: number
}

export interface WatchItem {
  ticker: string
  name: string
  price: number
  support: number
  resistance: number
  rangePct: number
  stance: string
  signals: string
  thesis: string
  plan: string
  series: number[]
  held: boolean
}

export interface LedgerEntry {
  id: number
  at: string
  kind: LedgerKind
  ticker: string | null
  units: number
  price: number
  currency: Currency
  amount: number
  fee: number
  note: string
  actor: string
}

export interface Note {
  id: number
  at: string
  author: string
  text: string
}

export interface Activity {
  id: number
  at: string
  actor: string
  summary: string
}

export interface FxPoint {
  at: string
  rate: number
  source: string
}

export interface NetWorthPoint {
  month: string
  cash: number
  investments: number
  liabilities: number
  netWorth: number
}

export interface Dashboard {
  version: number
  settings: { fxRate: number; usdFeeRate: number; autoPrices: boolean; newsTopics: string[]; newsMuted: string[] }
  valuation: Valuation
  holdings: Holding[]
  allocation: AllocationSlice[]
  budget: BudgetLine[]
  budgetSummary: BudgetSummary
  watchlist: WatchItem[]
  ledger: LedgerEntry[]
  notes: Note[]
  activity: Activity[]
  fxHistory: FxPoint[]
  netWorthHistory: NetWorthPoint[]
}

export interface ApiKey {
  id: string
  name: string
  prefix: string
  readOnly: boolean
  createdAt: string
  lastUsedAt: string | null
}

export interface ProblemDetails {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
}

// ------------------------------------------------------------------ money (accounts and statements)

export type AccountKind = 'bank' | 'wallet' | 'broker' | 'card'
export type SpendCategory =
  | 'other' | 'food' | 'transport' | 'airtime' | 'bills' | 'shopping' | 'school' | 'giving' | 'investing'
  | 'fees' | 'cash' | 'transfer' | 'self' | 'income' | 'dividends' | 'refund'

export interface Account {
  id: string
  name: string
  institution: string
  kind: AccountKind
  currency: Currency
  mask: string
  balance: number
  balanceAsOf: string | null
  transactions: number
  firstOn: string | null
  lastOn: string | null
  hasHolder: boolean
  /** The whole number is saved; read it with api.accountNumber. */
  hasNumber: boolean
}

export interface Repayment {
  id: string
  transactionId: number | null
  person: string
  amount: number
  currency: Currency
  what: string
  note: string
  on: string
  paidOn: string | null
}

export interface AccountInput {
  name: string
  institution: string
  kind: AccountKind
  currency: Currency
  mask?: string
  balance?: number
  balanceAsOf?: string
  /** Left out keeps the saved one; empty forgets it. */
  number?: string
  chn?: string
  /** A broker's paying-in account and its bank. */
  depositNumber?: string
  depositBank?: string
}

export interface ImportResult {
  importId: string
  accountId: string
  accountName: string
  source: string
  from: string
  to: string
  opening: number
  closing: number
  totalIn: number
  totalOut: number
  lines: number
  added: number
  skipped: number
  /** Rows first read from an alert email that this statement confirmed. */
  confirmed: number
  verified: boolean
  issues: string[]
}

export interface Transaction {
  id: number
  accountId: string
  accountName: string
  postedOn: string
  narration: string
  counterparty: string
  amount: number
  balance: number | null
  category: SpendCategory
  categorySource: 'rule' | 'learned' | 'manual'
  /** Read from an alert email; no statement has confirmed it yet. */
  fromAlert: boolean
}

export interface TransactionFilter {
  account?: string
  from?: string
  to?: string
  category?: SpendCategory
  direction?: 'in' | 'out'
  q?: string
  offset?: number
  limit?: number
}

export interface TransactionPage {
  items: Transaction[]
  total: number
  offset: number
  limit: number
  sumIn: number
  sumOut: number
}

export interface Recategorised {
  transaction: Transaction
  alsoUpdated: number
  remembered: boolean
}

export interface MonthFlow {
  month: string
  in: number
  out: number
  spending: number
  net: number
  closing: number | null
  hasData: boolean
}

export interface CategoryFlow {
  key: SpendCategory
  direction: 'in' | 'out'
  amount: number
  count: number
  sharePct: number
  lastMonth: number
  priorAvg: number
}

export interface Recurring {
  counterparty: string
  category: SpendCategory
  amount: number
  cadence: 'weekly' | 'fortnightly' | 'monthly' | 'quarterly'
  monthlyCost: number
  count: number
  lastOn: string
  nextOn: string
  active: boolean
}

export interface Counterparty {
  name: string
  category: SpendCategory
  amount: number
  count: number
}

export interface Insight {
  tone: 'good' | 'warn' | 'info'
  title: string
  body: string
}

export interface Cashflow {
  currency: Currency
  accountId: string | null
  from: string | null
  to: string | null
  dataFrom: string | null
  dataTo: string | null
  totals: {
    in: number
    out: number
    net: number
    spending: number
    invested: number
    fees: number
    movedBetweenAccounts: number
    savingsRatePct: number
    avgMonthlySpending: number
    transactions: number
    months: number
  }
  months: MonthFlow[]
  categories: CategoryFlow[]
  recurring: Recurring[]
  topPayees: Counterparty[]
  topPayers: Counterparty[]
  fees: { total: number; count: number; breakdown: { label: string; amount: number; count: number }[] }
  largest: Transaction[]
  balance: { on: string; value: number }[]
  weekdaySpend: number[]
  insights: Insight[]
}

export interface CashCheck {
  inFinanceOs: number
  inAccounts: number
  difference: number
  accounts: number
}

export interface Reconcile {
  accounts: {
    id: string
    name: string
    institution: string
    currency: Currency
    balance: number
    balanceAsOf: string | null
    imports: number
    unverified: number
    coverageFrom: string | null
    coverageTo: string | null
    missingMonths: string[]
    chainBreaks: { on: string; expected: number; actual: number }[]
  }[]
  ngn: CashCheck
  usd: CashCheck
  checks: { status: 'ok' | 'warn' | 'fail'; title: string; detail: string }[]
  imports: {
    id: string
    accountId: string
    accountName: string
    at: string
    source: string
    from: string
    to: string
    added: number
    skipped: number
    verified: boolean
    issues: string
  }[]
}

// ------------------------------------------------------------------ market (automatic prices and news)

export interface Quote {
  ticker: string
  name: string
  market: Market
  price: number
  change: number
  changePct: number
  asOf: string
  /** Official closes, oldest first. Builds up one session at a time. */
  history: number[]
}

export type FeedKey = 'ngx' | 'us' | 'index' | 'fx' | 'news'

export interface Feed {
  key: FeedKey
  label: string
  source: string
  sourceUrl: string
  checkedAt: string | null
  ok: boolean
}

export interface MarketData {
  autoPrices: boolean
  feeds: Feed[]
  quotes: Quote[]
  index: { name: string; value: number; changePct: number; asOf: string; points: { on: string; value: number }[] } | null
  usIndex: Quote | null
  gainers: Quote[]
  losers: Quote[]
  fx: { ngnPerUsd: number; asOf: string } | null
}

export interface NewsItem {
  id: string
  title: string
  url: string
  source: string
  publishedAt: string
  summary: string
  region: 'ng' | 'world'
  /** Names you hold or watch that the headline mentions. */
  tickers: string[]
  /** Topics you follow that the headline mentions. */
  topics: string[]
}

/** A name trading in Lagos. */
export interface Listed {
  ticker: string
  price: number
  changePct: number
}

export interface NewsFeed {
  checkedAt: string | null
  ok: boolean
  /** Every publisher there are headlines from, hidden ones included. */
  sources: string[]
  items: NewsItem[]
}

// ------------------------------------------------------------------ bank email

export type MailBankKey = 'uba' | 'access' | 'opay' | 'bamboo'

export interface MailBank {
  key: MailBankKey
  name: string
  alertFrom: string
  statementFrom: string | null
  alerts: boolean
  statements: boolean
  /** Your own choice of account; null while the app picks. */
  accountId: string | null
  /** Where emails actually go; null when there is no account to use. */
  filesInto: string | null
  hasPassword: boolean
  /** The account number gives the password, so there is nothing to type. */
  passwordFromNumber: boolean
  passwordHint: string
  added: number
  locked: number
  unread: number
}

export interface Mail {
  status: 'off' | 'connected' | 'reconnect'
  clientId: string
  hasSecret: boolean
  address: string
  followCash: boolean
  cashInApp: number
  cashInAccounts: number
  checkedAt: string | null
  problem: string
  progress: { bank: string; done: number; total: number } | null
  banks: MailBank[]
  recent: {
    bank: string
    kind: 'alert' | 'statement'
    receivedAt: string
    outcome: 'pending' | 'imported' | 'known' | 'otheraccount' | 'noaccount' | 'locked' | 'nottrusted' | 'unreadable'
    added: number
    detail: string
  }[]
}

export interface MailView {
  mail: Mail
  /** The address Google has to send you back to. */
  callbackUrl: string
}

// ---------------------------------------------------------------- notices

export interface Notice {
  key: string
  /** 1 needs you now, 2 worth knowing, 3 for reference. */
  priority: 1 | 2 | 3
  tone: 'good' | 'warn' | 'info'
  title: string
  body: string
  on: string | null
  new: boolean
  /** A page in the app, such as "money/activity". */
  go: string | null
  source: string | null
  stocks: { ticker: string; name: string; held: boolean; price: number | null; changePct: number | null }[] | null
  links: { title: string; url: string; source: string }[] | null
}

export interface Notices {
  unread: number
  groups: { key: string; label: string; hint: string | null; items: Notice[] }[]
}

export interface Dividends {
  thisMonth: number
  thisYear: number
  allTime: number
  months: { month: string; amount: number }[]
  years: { year: number; amount: number; count: number }[]
  payers: { name: string; ticker: string | null; amount: number; count: number }[]
  payments: { on: string; name: string; ticker: string | null; amount: number }[]
}
