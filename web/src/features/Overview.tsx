import { useMemo, useState } from 'react'
import { api } from '../api/client'
import type { Dashboard, Holding, NewsItem } from '../api/types'
import { ago, month, ngn, ownPct, price, share, signed, tone } from '../lib/format'
import { hideIn, isHidden } from '../lib/privacy'
import { useApp } from '../state/actions'
import { dayMove } from '../state/dayMove'
import type { Go } from '../state/prefs'
import { useAccounts } from '../state/useMoney'
import { Card, Delta, Figure, Figures, Money } from '../ui/Bits'
import { OwnAreaChart, Sparkline } from '../ui/charts'
import { Fresh } from '../ui/Fresh'
import Icon from '../ui/Icon'
import { seen } from '../ui/motion'
import { Rows } from '../ui/Rows'
import { NewsList } from '../ui/News'
import { owedTotal, stillOwed, useRepayments } from './money/useRepayments'
import Wallet from './money/Wallet'
import { MIN_HISTORY } from './Research'
import Today from './Today'

const SLICE_COLORS: Record<string, string> = {
  ngx: 'var(--cat-1)',
  us: 'var(--cat-4)',
  'ngn-cash': 'var(--cat-2)',
  'usd-cash': 'var(--cat-3)',
}

export default function Overview({ go, name }: { go: Go; name: string }) {
  const { data, market, open } = useApp()
  const accounts = useAccounts()
  const owed = useRepayments()
  const owers = new Set(stillOwed(owed.list).map((r) => r.person.toLowerCase())).size
  const v = data.valuation
  const day = dayMove(data.holdings, data.settings.fxRate, market.quote)
  // Your own names first, then Nigeria, then the world. The sort is stable, so each group stays newest first.
  const rank = (n: NewsItem) => (n.tickers.length > 0 ? 0 : n.region === 'ng' ? 1 : 2)
  const news = [...(market.news?.items ?? [])].sort((a, b) => rank(a) - rank(b)).slice(0, 6)
  const isEmpty = data.holdings.length === 0 && v.netWorth === 0 && data.budget.length === 0

  if (isEmpty) return <Welcome />

  return (
    <div className="page">
      <Today name={name} go={go} />

      <Lead data={data} />

      <Wallet accounts={accounts} onActivity={(id) => go('money', 'activity', id)} />

      <Figures label="At a glance">
        <Figure
          label="Investments"
          value={ngn(v.investmentsNgn)}
          sub={
            day ? (
              <>
                <span className={`tone-${tone(day.amount)}`}>
                  <Money>{signed(day.amount, ngn)}</Money> <span className="num">({ownPct(day.pct)})</span>
                </span>{' '}
                {day.label}
              </>
            ) : (
              <>
                <Money>{ngn(v.costBasisNgn)}</Money> put in
              </>
            )
          }
          onClick={() => go('investments')}
        />
        <Figure
          label="Gain on shares"
          value={signed(v.unrealizedPnl, ngn)}
          tone={tone(v.unrealizedPnl)}
          sub={
            <>
              <span className="num">{ownPct(v.unrealizedPnlPct)}</span> on <Money>{ngn(v.costBasisNgn)}</Money>
            </>
          }
          onClick={() => go('investments')}
        />
        <Figure
          label="Owed to you"
          value={ngn(owedTotal(owed.list))}
          sub={owers === 0 ? 'nobody owes you' : `by ${owers} ${owers === 1 ? 'person' : 'people'}`}
          onClick={() => go('money', 'cash')}
        />
        <Figure label="Savings rate" value={share(data.budgetSummary.savingsRatePct)} sub="of monthly income, by your plan" onClick={() => go('money', 'budget')} plain />
      </Figures>

      <div className="cols">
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
              {data.holdings.slice(0, 8).map((h) => (
                <li key={h.ticker}>
                  <Position h={h} onOpen={() => open({ kind: 'position', holding: h })} />
                </li>
              ))}
            </ul>
          )}
          <div className="card-foot">
            <Fresh feed="ngx" prefix="Prices" />
          </div>
        </Card>
        <Allocation data={data} />
        <Activity data={data} go={go} />
      </div>

      {news.length > 0 && (
        <section className="briefing" aria-labelledby="ov-news">
          <header className="section-head">
            <h2 className="section-title" id="ov-news">
              Latest for you
            </h2>
            <button type="button" className="link-btn" onClick={() => go('research', 'news')}>
              All news <Icon name="right" size={14} />
            </button>
          </header>
          <NewsList items={news} compact />
          <Fresh feed="news" />
        </section>
      )}
    </div>
  )
}

/** One position: the name, the shape of its recent closes, and what it is worth now. */
function Position({ h, onOpen }: { h: Holding; onOpen: () => void }) {
  const { market } = useApp()
  const q = market.quote(h.ticker, h.market)
  return (
    <button type="button" className="row row--trend" onClick={onOpen}>
      <span className={`ticker-badge ticker-badge--${h.market.toLowerCase()}`}>{h.ticker.slice(0, 4)}</span>
      <span className="row-main">
        <span className="row-title">{h.ticker}</span>
        <span className="row-sub">{h.name}</span>
      </span>
      {q && q.history.length >= MIN_HISTORY && <Sparkline series={q.history} width={96} height={32} />}
      <span className="row-end">
        <Money className="row-title">{ngn(h.valueNgn)}</Money>
        {q ? <Delta value={q.changePct} size="sm" /> : <span className="muted small">typed price</span>}
      </span>
      <Icon name="right" size={16} className="go-mark" />
    </button>
  )
}

/** What changed in the portfolio, and who changed it. */
function Activity({ data, go }: { data: Dashboard; go: Go }) {
  return (
    <Card
      title="Recent changes"
      action={
        <button type="button" className="link-btn" onClick={() => go('journal', 'changes')}>
          See all <Icon name="right" size={14} />
        </button>
      }
    >
      <Rows className="timeline">
        {data.activity.slice(0, 5).map((a) => (
          <li key={a.id}>
            <span className={`tl-dot${a.actor.startsWith('key:') ? ' tl-dot--agent' : ''}`} aria-hidden="true" />
            <span className="tl-text">{hideIn(a.summary)}</span>
            <span className="tl-meta">
              {a.actor.startsWith('key:') && <span className="pill pill--agent">{a.actor.slice(4)}</span>}
              {ago(a.at)}
            </span>
          </li>
        ))}
      </Rows>
    </Card>
  )
}

/** What you are worth, how that moved, and the line that got it here. */
function Lead({ data }: { data: Dashboard }) {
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
    <section className="lead">
      <div className="lead-text">
        <h1 className="lead-label">Net worth{shown ? `, ${shown.label}` : ''}</h1>
        <Money className="lead-value" intro still={scrub != null}>{ngn(value)}</Money>
        <p className="lead-change">
          <span className={`strong tone-${t}`}>
            <Money still={scrub != null}>{signed(change, ngn)}</Money> <span className="num">({ownPct(changePct)})</span>
          </span>{' '}
          {points.length > 1 ? `since ${points[0]!.label}` : 'tracking starts this month'}
        </p>
        <p className="lead-note">
          <span className="num">{price(data.settings.fxRate)}</span> to the dollar
          {v.liabilities > 0 && (
            <>
              {', after '}
              <Money>{ngn(v.liabilities)}</Money> owed
            </>
          )}
        </p>
      </div>
      {points.length > 1 ? (
        <div className="lead-chart">
          <OwnAreaChart points={points} height={196} tone={t === 'loss' ? 'loss' : 'gain'} onScrub={setScrub} ariaLabel="Net worth by month" />
        </div>
      ) : (
        <p className="lead-wait">
          <Icon name="investments" size={18} />
          <span>Your net worth chart builds month by month. A snapshot is saved every time something changes.</span>
        </p>
      )}
    </section>
  )
}

/** Where the money sits: one bar for the whole, then a line for each part. */
function Allocation({ data }: { data: Dashboard }) {
  const parts = data.allocation.filter((a) => a.valueNgn > 0)
  return (
    <Card title="Where your money sits">
      <div ref={seen} className="split" aria-hidden="true">
        {parts.map((a) => (
          <span key={a.key} style={{ flexGrow: isHidden() ? 1 : a.pct, background: SLICE_COLORS[a.key] }} />
        ))}
      </div>
      <ul className="split-list">
        {data.allocation.map((a) => (
          <li key={a.key}>
            <span className="swatch" style={{ background: SLICE_COLORS[a.key] }} />
            <span className="legend-label">{a.label}</span>
            <span className="legend-pct num">{share(a.pct, 1)}</span>
            <Money className="legend-value">{ngn(a.valueNgn)}</Money>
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
      <section className="welcome card">
        <span className="welcome-icon" aria-hidden="true">
          <Icon name="sparkle" size={26} />
        </span>
        <h1>Welcome to Finance OS</h1>
        <p>Your net worth, Naira and dollar positions, budget and research in one private place. Start with your cash, or explore with sample data.</p>
        <div className="welcome-actions">
          <button type="button" className="btn btn--primary btn--lg" onClick={() => open({ kind: 'balances' })}>
            Enter my cash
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
