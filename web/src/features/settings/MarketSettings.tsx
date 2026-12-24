import { useState } from 'react'
import { api } from '../../api/client'
import { useApp } from '../../state/actions'
import { Card, Field } from '../../ui/Bits'
import { Fresh, RefreshButton } from '../../ui/Fresh'
import Icon from '../../ui/Icon'
import { Setting, Switch } from '../../ui/inputs'

/** Prices, the dollar rate and news arrive by themselves. This says where from, and lets you shape them. */
export default function MarketSettings() {
  const { data, market, run, toast, open } = useApp()
  const { settings } = data
  const muted = new Set(settings.newsMuted.map((s) => s.toLowerCase()))
  // A hidden publisher with no headlines today still needs its switch, or it could never come back.
  const sources = [...new Set([...(market.news?.sources ?? []), ...settings.newsMuted])]

  return (
    <>
      <Card title="Prices" action={<RefreshButton label="Check now" />}>
        <Setting title="Automatic prices" note="Positions, your watchlist and the dollar rate follow the market. Turn it off to keep only the prices you type.">
          <Switch
            label="Automatic prices"
            on={settings.autoPrices}
            onChange={async (on) => {
              if (await run(() => api.settings({ autoPrices: on }))) toast(on ? 'Prices now update by themselves' : 'Prices stay as you type them')
            }}
          />
        </Setting>
        <Setting title="US trading fee" note={`${+(settings.usdFeeRate * 100).toFixed(2)}% on each US buy and sell`}>
          <button type="button" className="btn" onClick={() => open({ kind: 'fee' })}>
            Change
          </button>
        </Setting>
        <ul className="feeds" aria-label="Where the data comes from">
          {market.market?.feeds.map((f) => (
            <li key={f.key}>
              <div>
                <div className="strong small">{f.label}</div>
                <a href={f.sourceUrl} target="_blank" rel="noopener noreferrer">
                  {f.key === 'fx' ? 'Rates By Exchange Rate API' : f.source}
                  <span className="sr-only"> (opens in a new tab)</span>
                </a>
              </div>
              <Fresh feed={f.key} />
            </li>
          ))}
        </ul>
        <p className="muted small">NGX publishes its latest traded prices, not every tick. These are free public sources: if one stops answering, the last price stays and this list says so.</p>
      </Card>

      <Topics />

      <Card title="Publishers">
        <p className="muted small pad-b">Turn one off and its headlines disappear everywhere in the app.</p>
        {sources.length === 0 ? (
          <p className="muted small">They show up here after the first news update.</p>
        ) : (
          <ul className="sources">
            {sources.map((s) => {
              const on = !muted.has(s.toLowerCase())
              return (
                <li key={s}>
                  <button
                    type="button"
                    className={`chip-btn source${on ? ' is-on' : ''}`}
                    aria-pressed={on}
                    onClick={() => void run(() => api.settings({ newsMuted: on ? [...settings.newsMuted, s] : settings.newsMuted.filter((m) => m.toLowerCase() !== s.toLowerCase()) }))}
                  >
                    <Icon name={on ? 'check' : 'close'} size={14} stroke={2.2} />
                    {s}
                  </button>
                </li>
              )
            })}
          </ul>
        )}
      </Card>
    </>
  )
}

const IDEAS = ['Dangote', 'Interest rates', 'Oil price', 'Naira', 'Dividends', 'Bitcoin']

function Topics() {
  const { data, market, run, toast } = useApp()
  const topics = data.settings.newsTopics
  const [text, setText] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const save = async (next: string[]) => {
    setBusy(true)
    const ok = await run(() => api.settings({ newsTopics: next }))
    if (ok && next.length > topics.length) void market.refresh().catch(() => {}) // fetch the new topic now, not at the next round
    setBusy(false)
    return ok
  }
  const add = async (raw: string) => {
    const t = raw.trim().replace(/\s+/g, ' ')
    if (topics.some((x) => x.toLowerCase() === t.toLowerCase())) return setError('You already follow that.')
    if (t.length < 4 || t.length > 40 || !/^[\p{L}\p{N} &.-]+$/u.test(t)) return setError('Use 4 to 40 letters or numbers.')
    if (await save([...topics, t])) {
      setText('')
      toast(`Following ${t}`)
    }
  }

  return (
    <Card title="News topics">
      <p className="muted small pad-b">Your own companies are followed already. Add anything else you want headlines about, up to 8.</p>
      {topics.length > 0 && (
        <ul className="sources pad-b">
          {topics.map((t) => (
            <li key={t}>
              <span className="chip">
                {t}
                <button type="button" aria-label={`Stop following ${t}`} disabled={busy} onClick={() => void save(topics.filter((x) => x !== t))}>
                  <Icon name="close" size={14} stroke={2.2} />
                </button>
              </span>
            </li>
          ))}
        </ul>
      )}
      {topics.length < 8 && (
        <form
          onSubmit={(e) => {
            e.preventDefault()
            if (text.trim()) void add(text)
          }}
        >
          <Field label="Add a topic" error={error || undefined}>
            <span className="inline-save">
              <input
                className="input"
                value={text}
                maxLength={40}
                placeholder="e.g. Interest rates"
                onChange={(e) => {
                  setText(e.target.value)
                  setError('')
                }}
              />
              <button type="submit" className="btn btn--primary" aria-busy={busy} disabled={!text.trim()}>
                Follow
              </button>
            </span>
          </Field>
          <div className="chips">
            {IDEAS.filter((i) => !topics.some((t) => t.toLowerCase() === i.toLowerCase()))
              .slice(0, 5)
              .map((i) => (
                <button key={i} type="button" className="chip-btn" disabled={busy} onClick={() => void add(i)}>
                  + {i}
                </button>
              ))}
          </div>
        </form>
      )}
    </Card>
  )
}
