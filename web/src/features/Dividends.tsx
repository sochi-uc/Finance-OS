import { useEffect, useState, type CSSProperties } from 'react'
import { api } from '../api/client'
import type { Dividends as Data } from '../api/types'
import { day, month, ngn } from '../lib/format'
import { isHidden } from '../lib/privacy'
import { BANKING_EVENT } from '../state/usePortfolio'
import { Card, Money } from '../ui/Bits'
import { seen } from '../ui/motion'

/** Null while loading, or if it failed. */
function useDividends() {
  const [data, setData] = useState<Data | null>(null)
  useEffect(() => {
    const c = new AbortController()
    const load = () => void api.dividends(c.signal).then(setData, () => {})
    load()
    window.addEventListener(BANKING_EVENT, load)
    return () => {
      c.abort()
      window.removeEventListener(BANKING_EVENT, load)
    }
  }, [])
  return data
}

/** What your shares have really paid you: by month, by year and by company. */
export default function Dividends() {
  const d = useDividends()
  const [at, setAt] = useState<number | null>(null)
  if (!d || d.allTime === 0) return null
  const most = Math.max(...d.months.map((m) => m.amount), 1)
  const shown = at === null ? null : d.months[at]!

  return (
    <Card title="Dividends">
      <div className="div-layout">
        <div>
          <p className="label">{shown ? month(shown.month) : 'This month'}</p>
          <Money className="div-big">{ngn(shown ? shown.amount : d.thisMonth, true)}</Money>
          <div ref={seen} className="div-bars" role="group" aria-label="Dividends by month" onPointerLeave={() => setAt(null)}>
            {d.months.map((m, i) => (
              <button
                key={m.month}
                type="button"
                className={`div-bar${at === i ? ' is-on' : ''}${i === d.months.length - 1 ? ' is-now' : ''}${m.amount === 0 ? ' is-none' : ''}`}
                style={{ '--h': isHidden() ? 0.3 : m.amount / most, '--i': i } as CSSProperties}
                aria-label={`${month(m.month)}: ${ngn(m.amount, true)}`}
                onPointerEnter={() => setAt(i)}
                onFocus={() => setAt(i)}
                onBlur={() => setAt(null)}
                onClick={() => setAt(i)}
              >
                <span className="div-fill" />
                <span className="div-label" aria-hidden="true">
                  {month(m.month).slice(0, 1)}
                </span>
              </button>
            ))}
          </div>
        </div>
        <div>
          <dl className="facts">
            {d.years.slice(0, 3).map((y) => (
              <div key={y.year}>
                <dt>
                  {y.year}, {y.count} payment{y.count === 1 ? '' : 's'}
                </dt>
                <dd>
                  <Money>{ngn(y.amount, true)}</Money>
                </dd>
              </div>
            ))}
            {d.payers.slice(0, 5).map((p) => (
              <div key={p.name}>
                <dt>From {p.name}</dt>
                <dd>
                  <Money>{ngn(p.amount, true)}</Money>
                </dd>
              </div>
            ))}
          </dl>
          <p className="muted small div-note">
            Last paid {day(d.payments[0]!.on)}. After tax, from your bank’s own records.
          </p>
        </div>
      </div>
    </Card>
  )
}
