import { useMemo, useState } from 'react'
import type { Quote, WatchItem } from '../api/types'
import { num, pct, price } from '../lib/format'
import { useApp } from '../state/actions'
import type { MarketSection } from '../state/prefs'
import { Card, Delta, Empty, Segmented, Spinner, Tabs } from '../ui/Bits'
import { AreaChart, RangeBar, Sparkline } from '../ui/charts'
import { Fresh, RefreshButton } from '../ui/Fresh'
import Icon from '../ui/Icon'
import { useGlide } from '../ui/motion'
import { WaitingRows } from '../ui/Waiting'
import { NewsList } from '../ui/News'

/** Fewer closes than this draw a line that looks like a trend but isn't one. */
export const MIN_HISTORY = 5

/** Levels were set for another price: more than a quarter beyond either end of the range. */
export const levelsAreOld = (w: WatchItem) => w.resistance > w.support && (w.price > w.resistance * 1.25 || w.price < w.support * 0.75)

/** Markets: what the exchanges did, the news that touches your names, and your watchlist. */
export default function Markets({ section }: { section: MarketSection }) {
  const { open } = useApp()
  return (
    <div className="page">
      <header className="page-head">
        <div>
          <h1 className="page-title">Markets</h1>
          <p className="page-sub">
            <Fresh feed="ngx" prefix="NGX prices" />
          </p>
        </div>
        <div className="page-actions">
          <RefreshButton />
        </div>
      </header>

      <Board />

      <div className="toolbar toolbar--tabs">
        <Tabs<MarketSection>
          label="Markets"
          value={section}
          href={(s) => `#/research/${s}`}
          options={[
            { value: 'watchlist', label: 'Watchlist' },
            { value: 'news', label: 'News' },
          ]}
        />
        {section === 'watchlist' && (
          <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'watch' })}>
            <Icon name="plus" size={16} stroke={2} /> Add to watchlist
          </button>
        )}
      </div>

      {section === 'news' ? <News /> : <Watchlist />}
    </div>
  )
}

// ------------------------------------------------------------------ the day

const dateLabel = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short', year: '2-digit', timeZone: 'UTC' })

function Board() {
  const { market } = useApp()
  const m = market.market
  const points = useMemo(() => (m?.index?.points ?? []).map((p) => ({ label: dateLabel.format(new Date(p.on)), value: p.value })), [m?.index])
  const [scrub, setScrub] = useState<number | null>(null)
  const index = m?.index

  return (
    <div className="board">
      <section className="card board-index" aria-label="NGX All-Share Index">
        {index ? (
          <>
            <div className="label">NGX All-Share{scrub != null ? ` · ${points[scrub]?.label}` : ` · close ${dateLabel.format(new Date(index.asOf))}`}</div>
            <div className="board-value num">
              {num(scrub != null ? points[scrub]!.value : index.value)}
              {scrub == null && <Delta value={index.changePct} size="sm" />}
            </div>
            <AreaChart points={points} height={232} tone={points.at(-1)!.value >= points[0]!.value ? 'gain' : 'loss'} onScrub={setScrub} ariaLabel="NGX All-Share Index over the past year" />
          </>
        ) : (
          <div className="board-wait">{m || market.failed ? <p className="muted">The index hasn’t loaded yet. It’s retried automatically.</p> : <Spinner label="Loading the index" />}</div>
        )}
      </section>

      <section className="card board-side" aria-label="Other markets">
        <dl className="facts">
          <div>
            <dt>S&amp;P 500</dt>
            <dd className="fact-pair">
              <span className="num">{m?.usIndex ? num(m.usIndex.price) : '–'}</span>
              {m?.usIndex && <Delta value={m.usIndex.changePct} size="sm" />}
            </dd>
          </div>
          <div>
            <dt>Naira per dollar</dt>
            <dd className="num">{m?.fx ? `₦${num(m.fx.ngnPerUsd)}` : '–'}</dd>
          </div>
        </dl>
        <div className="movers">
          <Movers title="Up most on NGX" list={m?.gainers} />
          <Movers title="Down most on NGX" list={m?.losers} />
        </div>
      </section>
    </div>
  )
}

function Movers({ title, list }: { title: string; list?: Quote[] }) {
  return (
    <div>
      <h2 className="sub-head">{title}</h2>
      {!list?.length ? (
        <p className="muted small">{list ? 'No moves in the latest session.' : 'Loading…'}</p>
      ) : (
        <ul className="mover-list">
          {list.map((q) => (
            <li key={q.ticker}>
              <span className="mover-name">{q.ticker}</span>
              <span className={`num tone-${q.changePct >= 0 ? 'gain' : 'loss'}`}>{pct(q.changePct, 1)}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

// ------------------------------------------------------------------ news

type Scope = 'yours' | 'ng' | 'world'
const PAGE = 20

function News() {
  const { market } = useApp()
  const items = market.news?.items
  const yours = items?.filter((n) => n.tickers.length > 0) ?? []
  const [picked, setPicked] = useState<Scope | null>(null)
  const [shown, setShown] = useState(PAGE)
  const scope: Scope = picked ?? (items && yours.length === 0 ? 'ng' : 'yours')
  const list = scope === 'yours' ? yours : (items ?? []).filter((n) => n.region === scope)

  return (
    <Card>
      <div className="news-head">
        <Segmented<Scope>
          label="Which news"
          value={scope}
          onChange={(s) => {
            setPicked(s)
            setShown(PAGE)
          }}
          options={[
            { value: 'yours', label: 'Your names' },
            { value: 'ng', label: 'Nigeria' },
            { value: 'world', label: 'World' },
          ]}
        />
        <Fresh feed="news" />
      </div>
      {!items ? (
        <div className="pad">{market.failed ? <p className="muted">Couldn’t load the news. It’s retried when you come back to this tab.</p> : <WaitingRows label="Loading the news" />}</div>
      ) : list.length === 0 ? (
        <Empty
          icon="news"
          title={scope === 'yours' ? 'Nothing about your names' : 'No headlines yet'}
          body={scope === 'yours' ? 'Headlines from the last two weeks that name something you hold or watch show up here.' : 'The feeds are checked every 15 minutes.'}
        />
      ) : (
        <>
          <NewsList items={list.slice(0, shown)} />
          {list.length > shown && (
            <button type="button" className="btn btn--block" onClick={() => setShown((s) => s + PAGE)}>
              Show {Math.min(PAGE, list.length - shown)} more
            </button>
          )}
        </>
      )}
    </Card>
  )
}

// ------------------------------------------------------------------ watchlist

function Watchlist() {
  const { data, open, market } = useApp()
  const grid = useGlide<HTMLDivElement>()
  if (data.watchlist.length === 0) {
    return (
      <Card>
        <Empty
          icon="research"
          title="Nothing on your watchlist"
          body="Add a name with your support, resistance and plan. Its price then updates by itself."
          action={
            <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'watch' })}>
              Add your first share
            </button>
          }
        />
      </Card>
    )
  }
  return (
    <div ref={grid} className="research-grid">
      {data.watchlist.map((w) => {
        const q = market.quote(w.ticker)
        const old = levelsAreOld(w)
        const show = (v: number, precise = false) => (q?.market === 'US' ? price(v, 'USD') : price(v, 'NGN', precise))
        return (
          <button key={w.ticker} type="button" className="research card" onClick={() => open({ kind: 'dossier', item: w })}>
            <span className="research-top">
              <span className="research-id">
                <span className="research-ticker">
                  {w.ticker}
                </span>
                <span className="row-sub">{w.name}</span>
              </span>
              <span className="research-price">
                <span className="num strong">{show(w.price, true)}</span>
                {q ? <Delta value={q.changePct} size="sm" /> : <span className="muted small">typed price</span>}
              </span>
            </span>
            {q && q.history.length >= MIN_HISTORY && <Sparkline series={q.history} width={260} height={44} />}
            {old ? (
              <span className="research-old">
                <Icon name="alert" size={15} />
                <span>
                  Your levels ({show(w.support)} to {show(w.resistance)}) are far from today’s price
                </span>
              </span>
            ) : (
              w.resistance > w.support && (
                <span className="research-range">
                  <RangeBar support={w.support} resistance={w.resistance} price={w.price} pct={w.rangePct} />
                  <span className="range-labels num">
                    <span>Support {show(w.support)}</span>
                    <span>Resistance {show(w.resistance)}</span>
                  </span>
                </span>
              )
            )}
            {(w.held || w.stance || !old) && (
              <span className="research-pills">
                {w.held && <span className="pill pill--gain">Held</span>}
                {w.stance && <span className="pill">{w.stance}</span>}
                {!old && w.resistance > w.support && w.price < w.support && <span className="pill pill--warn">Below support</span>}
                {!old && w.resistance > w.support && w.price > w.resistance && <span className="pill pill--warn">Above resistance</span>}
              </span>
            )}
            {w.plan && <span className="research-plan">{w.plan}</span>}
          </button>
        )
      })}
    </div>
  )
}
