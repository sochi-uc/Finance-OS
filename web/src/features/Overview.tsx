import { useEffect, useMemo, useState } from 'react'
import { api } from '../api/client'
import type { Account, Dashboard, Market, NewsItem, Transaction } from '../api/types'
import { ago, month, ngn, pct, signed, tone, usd } from '../lib/format'
import { useApp } from '../state/actions'
import { dayMove } from '../state/dayMove'
import type { Go } from '../state/prefs'
import { useAccounts } from '../state/useMoney'
import { Card, Delta, Money } from '../ui/Bits'
import { AreaChart } from '../ui/charts'
import { Fresh } from '../ui/Fresh'
import Icon from '../ui/Icon'
import { NewsList } from '../ui/News'
import { CardRail } from './money/Accounts'
import { CATEGORY, shortDate, signedAmount } from './money/labels'

const SLICE_COLORS: Record<string, string> = {
  ngx: 'var(--cat-1)',
  us: 'var(--cat-4)',
  'ngn-cash': 'var(--cat-2)',
  'usd-cash': 'var(--cat-3)',
}

export default function Overview({ go }: { go: Go }) {
  const { data, market, open } = useApp()
  const accounts = useAccounts()
  const v = data.valuation
  const day = dayMove(data.holdings, data.settings.fxRate, market.quote)
  // Your own names first, then Nigeria, then the world. The sort is stable, so each group stays newest first.
  const rank = (n: NewsItem) => (n.tickers.length > 0 ? 0 : n.region === 'ng' ? 1 : 2)
  const news = [...(market.news?.items ?? [])].sort((a, b) => rank(a) - rank(b)).slice(0, 6)
  const isEmpty = data.holdings.length === 0 && v.netWorth === 0 && data.budget.length === 0

  if (isEmpty) return <Welcome />

  return (
    <div className="page">
      <Hero data={data} />

      <div className="kpis">
        <Kpi
          label="Investments"
          value={ngn(v.investmentsNgn)}
          sub={
            day ? (
              <span className={`tone-${tone(day.amount)}`}>
                <Money>{signed(day.amount, ngn)}</Money> <span className="num">({pct(day.pct)})</span> <span className="muted">{day.label}</span>
              </span>
            ) : (
              <span className="muted">{ngn(v.costBasisNgn)} invested</span>
            )
          }
          onClick={() => go('investments')}
        />
        <Kpi label="Cash" value={ngn(v.cashNgn)} sub={<span className="muted">{ngn(v.ngnCash)} + {usd(v.usdCash)}</span>} onClick={() => go('money', 'cash')} />
        <Kpi
          label="Unrealized P&L"
          value={signed(v.unrealizedPnl, ngn)}
          valueTone={tone(v.unrealizedPnl)}
          sub={
            <span className="muted">
              <span className="num">{pct(v.unrealizedPnlPct)}</span> on {ngn(v.costBasisNgn)}
            </span>
          }
          onClick={() => go('investments')}
        />
        <Kpi
          label="Savings rate"
          value={`${data.budgetSummary.savingsRatePct.toFixed(0)}%`}
          sub={<span className="muted">of monthly income</span>}
          onClick={() => go('money', 'budget')}
          plain
        />
      </div>

      {accounts && accounts.length > 0 && (
        <section className="accounts" aria-labelledby="ov-accounts">
          <div className="section-head">
            <h2 className="section-title" id="ov-accounts">
              Accounts
            </h2>
            <button type="button" className="link-btn" onClick={() => go('money', 'cash')}>
              Manage <Icon name="right" size={14} />
            </button>
          </div>
          <CardRail accounts={accounts} onSelect={() => go('money', 'cash')} />
        </section>
      )}

      <div className="grid-2">
        {accounts && <LatestMoney go={go} accounts={accounts} />}
        <Card
          title="Top positions"
          action={
            <button type="button" className="link-btn" onClick={() => go('investments')}>
              See all <Icon name="right" size={14} />
            </button>
          }
        >
          {data.holdings.length === 0 ? (
            <p className="muted pad">No positions yet.</p>
          ) : (
            <ul className="rows">
              {data.holdings.slice(0, 5).map((h) => (
                <li key={h.ticker}>
                  <button type="button" className="row" onClick={() => open({ kind: 'trade', side: 'buy', holding: h })}>
                    <span className={`ticker-badge ticker-badge--${h.market.toLowerCase()}`}>{h.ticker.slice(0, 4)}</span>
                    <span className="row-main">
                      <span className="row-title">{h.ticker}</span>
                      <span className="row-sub">{h.name}</span>
                    </span>
                    <span className="row-end">
                      <Money className="row-title">{ngn(h.valueNgn)}</Money>
                      <DayDelta ticker={h.ticker} market={h.market} />
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
          <div className="card-foot">
            <Fresh feed="ngx" prefix="Prices" />
          </div>
        </Card>
      </div>

      <div className="grid-2">
        {news.length > 0 && (
          <Card
            title="Latest for you"
            action={
              <button type="button" className="link-btn" onClick={() => go('research', 'news')}>
                All news <Icon name="right" size={14} />
              </button>
            }
          >
            <NewsList items={news} compact />
            <div className="card-foot">
              <Fresh feed="news" />
            </div>
          </Card>
        )}
        <div className="col">
          <Allocation data={data} />
          <Activity data={data} go={go} />
        </div>
      </div>
    </div>
  )
}

/** What changed in the portfolio, and who changed it. */
function Activity({ data, go }: { data: Dashboard; go: Go }) {
  return (
    <Card
      title="Recent activity"
      action={
        <button type="button" className="link-btn" onClick={() => go('journal')}>
          Journal <Icon name="right" size={14} />
        </button>
      }
    >
      <ul className="timeline">
        {data.activity.slice(0, 5).map((a) => (
          <li key={a.id}>
            <span className={`tl-dot${a.actor.startsWith('key:') ? ' tl-dot--agent' : ''}`} aria-hidden="true" />
            <span className="tl-text">{a.summary}</span>
            <span className="tl-meta">
              {a.actor.startsWith('key:') && <span className="pill pill--agent">{a.actor.slice(4)}</span>}
              {ago(a.at)}
            </span>
          </li>
        ))}
      </ul>
    </Card>
  )
}

/** The latest session's move, or a plain note when nobody publishes a price for the name. */
function DayDelta({ ticker, market: on }: { ticker: string; market: Market }) {
  const { market } = useApp()
  const q = market.quote(ticker, on)
  return q ? <Delta value={q.changePct} size="sm" /> : <span className="muted small">typed price</span>
}

function Hero({ data }: { data: Dashboard }) {
  const v = data.valuation
  const history = data.netWorthHistory
  const points = useMemo(
    () => (history.length ? history.map((s) => ({ label: month(s.month), value: s.netWorth })) : [{ label: 'Now', value: v.netWorth }]),
    [history, v.netWorth],
  )
  const [scrub, setScrub] = useState<number | null>(null)
  const shown = scrub != null ? points[scrub]! : null
  const value = shown?.value ?? v.netWorth
  const first = points[0]?.value ?? 0
  const change = value - first
  const changePct = first ? (change / Math.abs(first)) * 100 : 0
  const t = tone(change)

  return (
    <section className="hero card card--hero">
      <div className="hero-top">
        <div>
          <div className="label">Net worth{shown ? ` · ${shown.label}` : ''}</div>
          <div className="hero-value num">
            <Money>{ngn(value)}</Money>
          </div>
          <div className={`hero-change hero-change--${t}`}>
            <Money>{signed(change, ngn)}</Money>
            <span className="num">({pct(changePct)})</span>
            <span className="muted">{points.length > 1 ? `since ${points[0]!.label}` : 'tracking starts this month'}</span>
          </div>
        </div>
        <div className="hero-side">
          <div className="hero-stat">
            <span className="label">USD rate</span>
            <span className="num">{ngn(data.settings.fxRate, true)}</span>
          </div>
          {v.liabilities > 0 && (
            <div className="hero-stat">
              <span className="label">Liabilities</span>
              <Money>{ngn(v.liabilities)}</Money>
            </div>
          )}
        </div>
      </div>
      {points.length > 1 ? (
        <div className="reveal">
          <AreaChart points={points} height={190} tone={t === 'loss' ? 'loss' : 'gain'} onScrub={setScrub} ariaLabel="Net worth by month" />
        </div>
      ) : (
        <div className="hero-empty">
          <Icon name="investments" size={18} />
          <span>Your net-worth chart builds month by month. A snapshot is saved every time something changes.</span>
        </div>
      )}
    </section>
  )
}

function Kpi({
  label,
  value,
  sub,
  onClick,
  valueTone,
  plain,
}: {
  label: string
  value: string
  sub: React.ReactNode
  onClick: () => void
  valueTone?: string
  plain?: boolean
}) {
  return (
    <button type="button" className="kpi card" onClick={onClick}>
      <span className="label">{label}</span>
      {plain ? <span className="kpi-value num">{value}</span> : <Money className={`kpi-value${valueTone ? ` tone-${valueTone}` : ''}`}>{value}</Money>}
      <span className="kpi-sub">{sub}</span>
    </button>
  )
}

/** Where the money sits: one bar for the whole, then a line for each part. */
function Allocation({ data }: { data: Dashboard }) {
  const parts = data.allocation.filter((a) => a.valueNgn > 0)
  return (
    <Card title="Where your money sits">
      <div className="split" aria-hidden="true">
        {parts.map((a) => (
          <span key={a.key} style={{ flexGrow: a.pct, background: SLICE_COLORS[a.key] }} />
        ))}
      </div>
      <ul className="split-list">
        {data.allocation.map((a) => (
          <li key={a.key}>
            <span className="swatch" style={{ background: SLICE_COLORS[a.key] }} />
            <span className="legend-label">{a.label}</span>
            <span className="legend-pct num">{a.pct.toFixed(1)}%</span>
            <Money className="legend-value">{ngn(a.valueNgn)}</Money>
          </li>
        ))}
      </ul>
    </Card>
  )
}

/** The newest lines from every bank account. Hidden until there is at least one. */
function LatestMoney({ go, accounts }: { go: Go; accounts: Account[] }) {
  const [items, setItems] = useState<Transaction[] | null>(null)
  const ccy = new Map(accounts.map((a) => [a.id, a.currency]))
  useEffect(() => {
    const c = new AbortController()
    api.transactions({ limit: 5 }, c.signal).then((p) => setItems(p.items), () => {})
    return () => c.abort()
  }, [accounts])
  if (!items?.length) return null
  return (
    <Card
      title="Latest transactions"
      action={
        <button type="button" className="link-btn" onClick={() => go('money', 'activity')}>
          See all <Icon name="right" size={14} />
        </button>
      }
    >
      <ul className="rows">
        {items.map((t) => (
          <li key={t.id} className="row row--static">
            <span className="row-main">
              <span className="row-title">{t.counterparty}</span>
              <span className="row-sub">
                {shortDate(t.postedOn)} · {t.accountName} · {CATEGORY[t.category]}
              </span>
            </span>
            <Money className={`row-title${t.amount > 0 ? ' tone-gain' : ''}`}>{signedAmount(t.amount, ccy.get(t.accountId) ?? 'NGN')}</Money>
          </li>
        ))}
      </ul>
    </Card>
  )
}

function Welcome() {
  const { open, run, toast } = useApp()
  const [busy, setBusy] = useState(false)
  return (
    <div className="page">
      <section className="welcome card card--hero">
        <span className="welcome-icon" aria-hidden="true">
          <Icon name="sparkle" size={26} />
        </span>
        <h1>Welcome to Finance OS</h1>
        <p>Your net worth, Naira and dollar positions, budget and research in one private place. Start with your balances, or explore with sample data.</p>
        <div className="welcome-actions">
          <button type="button" className="btn btn--primary btn--lg" onClick={() => open({ kind: 'balances' })}>
            Set my balances
          </button>
          <button type="button" className="btn btn--lg" onClick={() => open({ kind: 'holding' })}>
            Add a position
          </button>
          <button
            type="button"
            className="btn btn--ghost btn--lg"
            aria-busy={busy}
            onClick={async () => {
              setBusy(true)
              if (await run(() => api.loadSample())) toast('Sample portfolio loaded')
              setBusy(false)
            }}
          >
            Explore with sample data
          </button>
        </div>
        <p className="muted small">
          Coming from Finance OS v1? Import your data from <a href="#/settings">Settings</a>.
        </p>
      </section>
    </div>
  )
}
