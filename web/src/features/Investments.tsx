import { useMemo, useState, type ReactNode } from 'react'
import { api } from '../api/client'
import type { Holding } from '../api/types'
import { money, ngn, ownPct, price, qty, share, signed, tone } from '../lib/format'
import { useApp } from '../state/actions'
import { dayMove } from '../state/dayMove'
import { Card, Delta, Empty, Money, Segmented } from '../ui/Bits'
import { Meter, Sparkline } from '../ui/charts'
import { Fresh, RefreshButton } from '../ui/Fresh'
import Icon from '../ui/Icon'
import { useGlide } from '../ui/motion'
import Dividends from './Dividends'
import { MIN_HISTORY } from './Research'

type Filter = 'all' | 'NGX' | 'US'
type Sort = 'value' | 'day' | 'pnl' | 'name'

export default function Investments() {
  const { data, market, open, run, toast } = useApp()
  const { quote } = market
  const [filter, setFilter] = useState<Filter>('all')
  const [sort, setSort] = useState<Sort>('value')
  const table = useGlide<HTMLTableSectionElement>()

  const rows = useMemo(() => {
    const list = data.holdings.filter((h) => filter === 'all' || h.market === filter)
    const moved = (h: Holding) => quote(h.ticker, h.market)?.changePct ?? Number.NEGATIVE_INFINITY
    return [...list].sort((a, b) => {
      if (sort === 'name') return a.ticker.localeCompare(b.ticker)
      if (sort === 'pnl') return b.pnlPct - a.pnlPct
      if (sort === 'day' && moved(a) !== moved(b)) return moved(b) - moved(a)
      return b.valueNgn - a.valueNgn
    })
  }, [data.holdings, filter, sort, quote])

  const value = rows.reduce((s, h) => s + h.valueNgn, 0)
  const cost = rows.reduce((s, h) => s + (h.currency === 'USD' ? h.costBasis * data.settings.fxRate : h.costBasis), 0)
  const pnl = value - cost
  const day = dayMove(rows, data.settings.fxRate, quote)
  const typed = data.holdings.filter((h) => !quote(h.ticker, h.market))
  const auto = data.settings.autoPrices
  const trends = rows.some((h) => (quote(h.ticker, h.market)?.history.length ?? 0) >= MIN_HISTORY)

  const remove = (h: Holding) =>
    open({
      kind: 'confirm',
      title: `Remove ${h.ticker}?`,
      body: 'This deletes the position without recording a sale. To record proceeds, use Sell instead.',
      confirm: 'Remove',
      onConfirm: async () => {
        const ok = await run(() => api.removeHolding(h.ticker))
        if (ok) toast(`${h.ticker} removed`)
        return ok
      },
    })

  return (
    <div className="page">
      <header className="page-head">
        <div className="lead-text">
          <h1 className="lead-label">Investments</h1>
          <Money className="lead-value">{ngn(value)}</Money>
          <p className="lead-change">
            <span className={`strong tone-${tone(pnl)}`}>
              <Money>{signed(pnl, ngn)}</Money>
            </span>{' '}
            since you bought
            {day && (
              <>
                {', '}
                <span className={`strong tone-${tone(day.amount)}`}>
                  <Money>{signed(day.amount, ngn)}</Money> <span className="num">({ownPct(day.pct)})</span>
                </span>{' '}
                {day.label === 'Today' ? 'today' : `on ${day.label}`}
              </>
            )}
          </p>
        </div>
        <div className="page-actions">
          <button type="button" className="btn" onClick={() => open({ kind: 'trade', side: 'sell' })} disabled={!data.holdings.length}>
            Sell
          </button>
          <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'trade', side: 'buy' })}>
            <Icon name="plus" size={16} stroke={2} /> Buy
          </button>
        </div>
      </header>

      <div className="toolbar">
        <Segmented
          label="Market"
          value={filter}
          onChange={setFilter}
          options={[
            { value: 'all', label: 'All' },
            { value: 'NGX', label: 'Naira · NGX' },
            { value: 'US', label: 'Dollar · US' },
          ]}
        />
        <div className="sort">
          <span className="muted small" aria-hidden="true">
            Sort by
          </span>
          <Segmented
            label="Sort"
            value={sort}
            onChange={setSort}
            options={[
              { value: 'value', label: 'Value' },
              { value: 'day', label: 'Day' },
              { value: 'pnl', label: 'Return' },
              { value: 'name', label: 'A–Z' },
            ]}
          />
        </div>
      </div>

      {rows.length === 0 ? (
        <Card>
          <Empty
            icon="investments"
            title="No positions"
            body={filter === 'all' ? 'Record your first buy, or add an existing position.' : 'Nothing in this market yet.'}
            action={
              <div className="row-actions">
                <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'trade', side: 'buy' })}>
                  Buy
                </button>
                <button type="button" className="btn" onClick={() => open({ kind: 'holding' })}>
                  Add existing position
                </button>
              </div>
            }
          />
        </Card>
      ) : (
        <Card className="card--flush">
          <HoldingList rows={rows} remove={remove} />
          <div className="table-wrap holdings-table">
            <table className="table">
              <caption className="sr-only">Holdings</caption>
              <thead>
                <tr>
                  <th scope="col">Asset</th>
                  <th scope="col" className="r">Units</th>
                  {trends && <th scope="col" className="trend">Trend</th>}
                  <th scope="col" className="r">Price</th>
                  <th scope="col" className="r nowrap">{day?.label ?? 'Day'}</th>
                  <th scope="col" className="r">Value</th>
                  <th scope="col" className="r">Return</th>
                  <th scope="col"><span className="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody ref={table}>
                {rows.map((h) => (
                  <tr key={h.ticker}>
                    <th scope="row">
                      <div className="asset">
                        <span className={`ticker-badge ticker-badge--${h.market.toLowerCase()}`}>{h.ticker.slice(0, 4)}</span>
                        <span>
                          <span className="row-title">{h.ticker}</span>
                          <span className="row-sub">{h.name}</span>
                        </span>
                      </div>
                    </th>
                    <td className="r num">
                      <Money>{qty(h.units)}</Money>
                      <span className="row-sub">at {money(h.avgCost, h.currency, true)}</span>
                    </td>
                    {trends && (
                      <td className="trend">
                        <Trend h={h} />
                      </td>
                    )}
                    <td className="r num">{price(h.price, h.currency)}</td>
                    <td className="r">
                      <DayCell h={h} />
                    </td>
                    <td className="r">
                      <Money className="strong">{money(h.marketValue, h.currency)}</Money>
                      <span className="weight" title="Share of your investments">
                        <Meter value={h.weightPct} max={100} />
                        <span className="num">{share(h.weightPct, 1)}</span>
                      </span>
                    </td>
                    <td className="r">
                      <Delta value={h.pnlPct} size="sm" own />
                      <Money className={`row-sub tone-${tone(h.pnl)}`}>{signed(h.pnl, (x) => money(x, h.currency))}</Money>
                    </td>
                    <td className="r">
                      <span className="row-actions">
                        <button type="button" className="btn btn--sm" onClick={() => open({ kind: 'trade', side: 'buy', holding: h })}>
                          Buy
                        </button>
                        <button type="button" className="btn btn--sm" onClick={() => open({ kind: 'trade', side: 'sell', holding: h })}>
                          Sell
                        </button>
                        <button type="button" className="icon-btn icon-btn--sm" onClick={() => open({ kind: 'holding', holding: h })} aria-label={`Edit ${h.ticker}`}>
                          <Icon name="pencil" size={15} />
                        </button>
                        <button type="button" className="icon-btn icon-btn--sm" onClick={() => remove(h)} aria-label={`Remove ${h.ticker}`}>
                          <Icon name="trash" size={15} />
                        </button>
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>
      )}

      <Dividends />

      {data.holdings.length > 0 && (
        <div className="card price-status">
          <div className="price-text">
            <Fresh feed="ngx" prefix="NGX prices" />
            <span className="muted small">
              {!auto
                ? 'Automatic prices are off in Settings, so every price is the one you typed.'
                : typed.length === 0
                  ? 'Every position follows its exchange.'
                  : `No exchange price for ${typed.map((h) => h.ticker).join(', ')}, so ${typed.length === 1 ? 'it keeps' : 'they keep'} the price you typed.`}
            </span>
          </div>
          <div className="row-actions">
            <RefreshButton />
            <button type="button" className="btn" onClick={() => open({ kind: 'prices' })}>
              <Icon name="pencil" size={15} /> Type a price
            </button>
          </div>
        </div>
      )}
      {data.holdings.some((h) => h.strategy) && (
        <Card title="Why you own them">
          <ul className="strategies">
            {data.holdings
              .filter((h) => h.strategy)
              .map((h) => (
                <li key={h.ticker}>
                  <span className="strong">{h.ticker}</span>
                  <span className="muted">{h.strategy}</span>
                </li>
              ))}
          </ul>
        </Card>
      )}
    </div>
  )
}

/** The shape of the last closes. Left out until there are enough of them to mean something. */
function Trend({ h }: { h: Holding }) {
  const { market } = useApp()
  const q = market.quote(h.ticker, h.market)
  return q && q.history.length >= MIN_HISTORY ? <Sparkline series={q.history} width={88} height={30} /> : null
}

/** The latest session's move on one position, in percent and money. */
function DayCell({ h }: { h: Holding }) {
  const { market } = useApp()
  const q = market.quote(h.ticker, h.market)
  if (!q) return <span className="muted small">typed price</span>
  return (
    <>
      <Delta value={q.changePct} size="sm" />
      <Money className={`row-sub tone-${tone(q.change)}`}>{signed(h.units * q.change, (x) => money(x, h.currency))}</Money>
    </>
  )
}

/** What one position is made of. */
export function PositionFacts({ h, name }: { h: Holding; name?: boolean }) {
  const fact = (label: string, value: ReactNode) => (
    <div>
      <dt>{label}</dt>
      <dd className="num">{value}</dd>
    </div>
  )
  return (
    <dl className="facts">
      {name && fact('Name', h.name)}
      {!name && fact('You hold', <><Money>{qty(h.units)}</Money> at {price(h.price, h.currency)}</>)}
      {fact('Average cost', money(h.avgCost, h.currency, true))}
      {fact(
        'Return',
        <span className="fact-pair">
          <Money className={`tone-${tone(h.pnl)}`}>{signed(h.pnl, (x) => money(x, h.currency))}</Money>
          <Delta value={h.pnlPct} size="sm" own />
        </span>,
      )}
      {h.currency === 'USD' && fact('In naira', <Money>{ngn(h.valueNgn)}</Money>)}
      {fact('Share of portfolio', share(h.weightPct, 1))}
    </dl>
  )
}

/** Phones: value and the day's move on one line, everything else a tap away. Nothing scrolls sideways. */
function HoldingList({ rows, remove }: { rows: Holding[]; remove: (h: Holding) => void }) {
  const { open } = useApp()
  const list = useGlide<HTMLDivElement>()
  return (
    <div ref={list} className="holdings-list">
      {rows.map((h) => (
        <details key={h.ticker} className="holding-item">
          <summary>
            <span className={`ticker-badge ticker-badge--${h.market.toLowerCase()}`}>{h.ticker.slice(0, 4)}</span>
            <span className="row-main">
              <span className="row-title">{h.ticker}</span>
              <span className="row-sub">
                <Money>{qty(h.units)}</Money> at {price(h.price, h.currency)}
              </span>
            </span>
            <span className="row-end">
              <Money className="row-title">{money(h.marketValue, h.currency)}</Money>
              <DayCell h={h} />
            </span>
            <Icon name="right" size={16} className="go-mark" />
          </summary>
          <div className="holding-body">
            <PositionFacts h={h} name />
            <div className="holding-actions">
              <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'trade', side: 'buy', holding: h })}>
                Buy
              </button>
              <button type="button" className="btn" onClick={() => open({ kind: 'trade', side: 'sell', holding: h })}>
                Sell
              </button>
              <button type="button" className="icon-btn" onClick={() => open({ kind: 'holding', holding: h })} aria-label={`Edit ${h.ticker}`}>
                <Icon name="pencil" size={17} />
              </button>
              <button type="button" className="icon-btn" onClick={() => remove(h)} aria-label={`Remove ${h.ticker}`}>
                <Icon name="trash" size={17} />
              </button>
            </div>
          </div>
        </details>
      ))}
    </div>
  )
}
