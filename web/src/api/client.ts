import type {
  Account,
  AccountInput,
  ApiKey,
  BudgetCategory,
  Cashflow,
  Dashboard,
  Dividends,
  ImportResult,
  Listed,
  MailBankKey,
  MailView,
  Market,
  MarketData,
  NewsFeed,
  Notices,
  ProblemDetails,
  Reconcile,
  Repayment,
  Recategorised,
  Side,
  SpendCategory,
  TransactionFilter,
  TransactionPage,
  User,
} from './types'

// Sent on every request. The API rejects cookie-authenticated writes without it (CSRF guard):
// a cross-site form can't set custom headers, and a cross-site fetch would need a CORS preflight
// that the API never grants.
const CLIENT_HEADER = { 'X-Finance-Client': 'web' } as const

export class ApiError extends Error {
  readonly status: number
  readonly problem: ProblemDetails | null

  constructor(status: number, problem: ProblemDetails | null) {
    super(messageFor(status, problem))
    this.name = 'ApiError'
    this.status = status
    this.problem = problem
  }

  fieldError(field: string): string | undefined {
    return this.problem?.errors?.[field]?.[0]
  }
}

function messageFor(status: number, p: ProblemDetails | null): string {
  const first = p?.errors && Object.values(p.errors).flat()[0]
  if (first) return first
  if (p?.detail) return p.detail
  if (status === 0) return 'Couldn’t reach Finance OS. Check your connection.'
  if (status === 429) return 'Too many tries. Give it a minute.'
  if (status === 403) return 'Not allowed.'
  return p?.title ?? `Request failed (${status}).`
}

let onUnauthorized: () => void = () => {}
export const setUnauthorizedHandler = (fn: () => void) => {
  onUnauthorized = fn
}

export async function request<T>(path: string, init: { method?: string; body?: unknown; form?: FormData; signal?: AbortSignal } = {}): Promise<T> {
  const headers: Record<string, string> = { ...CLIENT_HEADER, Accept: 'application/json' }
  if (init.body !== undefined) headers['Content-Type'] = 'application/json'
  // FormData: the browser sets multipart/form-data with its own boundary, so no Content-Type here.

  let res: Response
  try {
    res = await fetch(`/api${path}`, {
      method: init.method ?? 'GET',
      headers,
      credentials: 'same-origin',
      body: init.form ?? (init.body === undefined ? undefined : JSON.stringify(init.body)),
      signal: init.signal,
    })
  } catch (err) {
    if ((err as Error).name === 'AbortError') throw err
    throw new ApiError(0, null)
  }

  if (res.status === 401 && !path.startsWith('/auth/login')) onUnauthorized()
  if (res.status === 204) return undefined as T
  let data: unknown = null
  if (res.headers.get('Content-Type')?.includes('json')) {
    try {
      data = await res.json()
    } catch (err) {
      if ((err as Error).name === 'AbortError') throw err
      // The connection dropped halfway through the answer. That is a failure, not an empty answer.
      if (res.ok) throw new ApiError(0, null)
    }
  }
  if (!res.ok) throw new ApiError(res.status, data as ProblemDetails | null)
  return data as T
}

const post = <T = Dashboard>(path: string, body?: unknown) => request<T>(path, { method: 'POST', body: body ?? {} })
const put = <T = Dashboard>(path: string, body: unknown) => request<T>(path, { method: 'PUT', body })
const del = <T = Dashboard>(path: string) => request<T>(path, { method: 'DELETE' })
const seg = encodeURIComponent

/** ?a=1&b=2 from the defined, non-empty values only. */
function query(params: object): string {
  const q = new URLSearchParams()
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') q.set(k, String(v))
  const s = q.toString()
  return s ? `?${s}` : ''
}

export const api = {
  me: () => request<User>('/auth/me'),
  login: (email: string, password: string) => post<User>('/auth/login', { email, password }),
  register: (email: string, password: string, displayName: string) => post<User>('/auth/register', { email, password, displayName }),
  logout: () => post<void>('/auth/logout'),
  authOptions: () => request<{ registration: boolean }>('/auth/options'),
  rename: (displayName: string) => put<User>('/auth/profile', { displayName }),
  changePassword: (current: string, next: string) => post<void>('/auth/password', { current, next }),

  portfolio: (signal?: AbortSignal) => request<Dashboard>('/portfolio', { signal }),

  trade: (t: { side: Side; ticker: string; market: Market; units: number; price: number; settleFromCash: boolean; note?: string }) =>
    post('/trades', t),
  upsertHolding: (ticker: string, h: { name?: string; market: Market; units: number; avgCost: number; price: number; strategy?: string }) =>
    put(`/holdings/${seg(ticker)}`, h),
  removeHolding: (ticker: string) => del(`/holdings/${seg(ticker)}`),
  prices: (prices: Record<string, number>) => post('/prices', { prices }),

  setFx: (rate: number, source?: string) => post('/fx', { rate, source }),
  fundUsd: (b: { usd: number; rate?: number; feeNgn?: number; historical?: boolean; note?: string }) => post('/usd/fund', b),
  convertUsd: (b: { usd: number; rate?: number; note?: string }) => post('/usd/convert', b),
  balances: (b: { ngnCash?: number; usdCash?: number; liabilities?: number; note?: string }) => put('/balances', b),
  settings: (s: { usdFeeRate?: number; autoPrices?: boolean; newsTopics?: string[]; newsMuted?: string[] }) => put('/settings', s),

  addBudget: (b: { category: BudgetCategory; item: string; amount: number; notes?: string }) => post('/budget', b),
  updateBudget: (id: string, b: { category: BudgetCategory; item: string; amount: number; notes?: string }) => put(`/budget/${id}`, b),
  removeBudget: (id: string) => del(`/budget/${id}`),

  upsertWatch: (ticker: string, w: Record<string, unknown>) => put(`/watchlist/${seg(ticker)}`, w),
  removeWatch: (ticker: string) => del(`/watchlist/${seg(ticker)}`),

  addNote: (text: string) => post('/notes', { text }),
  removeNote: (id: number) => del(`/notes/${id}`),

  loadSample: () => post('/portfolio/sample'),
  importLegacy: (state: unknown) => post('/import/legacy', state),

  // Money: bank and wallet accounts, imported statements, cashflow and reconciliation.
  accounts: (signal?: AbortSignal) => request<Account[]>('/accounts', { signal }),
  addAccount: (a: AccountInput) => post<Account>('/accounts', a),
  updateAccount: (id: string, a: AccountInput) => put<Account>(`/accounts/${id}`, a),
  removeAccount: (id: string) => del<void>(`/accounts/${id}`),
  accountNumber: (id: string, signal?: AbortSignal) => request<{ number: string; chn: string; depositNumber: string; depositBank: string }>(`/accounts/${id}/number`, { signal }),
  repayments: (signal?: AbortSignal) => request<Repayment[]>('/repayments', { signal }),
  addRepayment: (r: { transactionId?: number; person: string; amount: number; what?: string; note?: string }) => post<Repayment>('/repayments', r),
  updateRepayment: (id: string, r: { person: string; amount: number; note?: string }) => put<Repayment>(`/repayments/${id}`, r),
  markRepaid: (id: string, paid: boolean) => put<Repayment>(`/repayments/${id}/paid`, { paid }),
  removeRepayment: (id: string) => del<void>(`/repayments/${id}`),
  importStatement: (accountId: string, file: File, password: string) => {
    const form = new FormData()
    form.append('file', file)
    if (password) form.append('password', password)
    return request<ImportResult>(`/accounts/${accountId}/statements`, { method: 'POST', form })
  },
  transactions: (f: TransactionFilter, signal?: AbortSignal) => request<TransactionPage>(`/transactions${query(f)}`, { signal }),
  recategorise: (id: number, category: SpendCategory, remember: boolean) =>
    put<Recategorised>(`/transactions/${id}/category`, { category, remember }),
  reclassify: () => post<{ checked: number; changed: number }>('/transactions/reclassify'),
  cashflow: (f: { account?: string; from?: string; to?: string }, signal?: AbortSignal) => request<Cashflow>(`/cashflow${query(f)}`, { signal }),
  reconcile: (signal?: AbortSignal) => request<Reconcile>('/reconcile', { signal }),

  notices: (signal?: AbortSignal) => request<Notices>('/notices', { signal }),
  seenNotices: (keys: string[]) => post<void>('/notices/seen', { keys }),
  dismissNotices: (keys: string[]) => post<void>('/notices/dismiss', { keys }),
  dividends: (signal?: AbortSignal) => request<Dividends>('/dividends', { signal }),

  // Market: read-only views of what the server fetched by itself, plus a nudge to check now.
  market: (signal?: AbortSignal) => request<MarketData>('/market', { signal }),
  news: (signal?: AbortSignal) => request<NewsFeed>('/news', { signal }),
  listed: () => request<Listed[]>('/market/listed'),
  refreshMarket: () => post<{ started: boolean }>('/market/refresh'),

  // Bank email: connect Gmail and choose what to read. Secrets go in and never come back.
  mail: (signal?: AbortSignal) => request<MailView>('/mail', { signal }),
  mailClient: (clientId: string, clientSecret: string) => put<MailView>('/mail/google', { clientId, clientSecret: clientSecret || undefined }),
  mailConnect: () => post<{ url: string }>('/mail/google/connect'),
  mailDisconnect: () => del<MailView>('/mail/google'),
  mailBank: (key: MailBankKey, b: { alerts?: boolean; statements?: boolean; accountId: string | null; password?: string; forgetPassword?: boolean }) =>
    put<MailView>(`/mail/banks/${key}`, b),
  mailOptions: (o: { followCash: boolean }) => put<MailView>('/mail/options', o),
  mailCheck: () => post<{ started: boolean }>('/mail/check'),

  keys: () => request<ApiKey[]>('/keys'),
  createKey: (name: string, readOnly: boolean) => post<{ key: ApiKey; secret: string }>('/keys', { name, readOnly }),
  revokeKey: (id: string) => del<void>(`/keys/${id}`),
}
