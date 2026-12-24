import { useState } from 'react'
import { api } from '../api/client'
import type { LedgerKind } from '../api/types'
import { ago, dayTime, money, qty } from '../lib/format'
import { hideIn } from '../lib/privacy'
import { useApp } from '../state/actions'
import type { JournalSection } from '../state/prefs'
import { Card, Empty, Money, Tabs } from '../ui/Bits'
import Icon from '../ui/Icon'
import { Rows } from '../ui/Rows'

const KIND: Record<LedgerKind, { label: string; tone: string }> = {
  buy: { label: 'Buy', tone: 'gain' },
  sell: { label: 'Sell', tone: 'loss' },
  'fund-usd': { label: 'Bought $', tone: 'accent' },
  'convert-usd': { label: 'Sold $', tone: 'accent' },
  adjustment: { label: 'Set by hand', tone: 'flat' },
}

/** Journal: what you were thinking, every trade, and what changed in the app. */
export default function Journal({ section: tab }: { section: JournalSection }) {
  const { data, run, toast, open } = useApp()
  const [text, setText] = useState('')
  const [busy, setBusy] = useState(false)

  const add = async () => {
    if (!text.trim()) return
    setBusy(true)
    if (await run(() => api.addNote(text.trim()))) {
      setText('')
      toast('Note saved')
    }
    setBusy(false)
  }

  return (
    <div className="page">
      <header className="page-head">
        <div>
          <h1 className="page-title">Journal</h1>
          <p className="page-sub">Your notes, your trades and everything that changed</p>
        </div>
      </header>

      <Tabs<JournalSection>
        label="Journal"
        value={tab}
        href={(s) => `#/journal/${s}`}
        options={[
          { value: 'notes', label: 'Notes' },
          { value: 'trades', label: 'Trades' },
          { value: 'changes', label: 'Changes' },
        ]}
      />

      {tab === 'notes' && (
        <>
          <Card>
            <div className="composer">
              <textarea
                className="input textarea"
                rows={3}
                placeholder="What are you thinking, and why?"
                value={text}
                maxLength={4000}
                onChange={(e) => setText(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) void add()
                }}
                aria-label="New note"
              />
              <div className="composer-foot">
                <span className="muted small keys-only">⌘/Ctrl + Enter to save</span>
                <button type="button" className="btn btn--primary btn--sm" aria-busy={busy} disabled={!text.trim()} onClick={add}>
                  Save note
                </button>
              </div>
            </div>
          </Card>
          {data.notes.length === 0 ? (
            <Card>
              <Empty icon="journal" title="No notes yet" body="Write down why before you act. You’ll be glad you did." />
            </Card>
          ) : (
            <Rows className="notes">
              {data.notes.map((n) => (
                <li key={n.id} className="note card">
                  <header>
                    <span className="strong">{n.author}</span>
                    <span className="muted small">{dayTime(n.at)}</span>
                    <button
                      type="button"
                      className="icon-btn icon-btn--sm note-del"
                      aria-label="Delete note"
                      onClick={() =>
                        open({
                          kind: 'confirm',
                          title: 'Delete note?',
                          body: 'This cannot be undone.',
                          confirm: 'Delete',
                          onConfirm: () => run(() => api.removeNote(n.id)),
                        })
                      }
                    >
                      <Icon name="trash" size={14} />
                    </button>
                  </header>
                  <p>{hideIn(n.text)}</p>
                </li>
              ))}
            </Rows>
          )}
        </>
      )}

      {tab === 'trades' && (
        <Card className="card--flush">
          {data.ledger.length === 0 ? (
            <Empty icon="journal" title="No trades yet" body="Shares and dollars you buy or sell are listed here." />
          ) : (
            <div className="table-wrap">
              <table className="table">
                <caption className="sr-only">Trades</caption>
                <thead>
                  <tr>
                    <th scope="col">When</th>
                    <th scope="col">Type</th>
                    <th scope="col">Asset</th>
                    <th scope="col" className="r">Units</th>
                    <th scope="col" className="r">Amount</th>
                    <th scope="col" className="hide-sm">Note</th>
                    <th scope="col" className="hide-sm">By</th>
                  </tr>
                </thead>
                <tbody>
                  {data.ledger.map((l) => (
                    <tr key={l.id}>
                      <td className="muted small nowrap">{dayTime(l.at)}</td>
                      <td>
                        <span className={`pill pill--${KIND[l.kind].tone}`}>{KIND[l.kind].label}</span>
                      </td>
                      <th scope="row" className="strong">{l.ticker ?? '–'}</th>
                      <td className="r num">{l.units ? qty(l.units) : '–'}</td>
                      <td className="r">
                        <Money>{l.amount ? money(l.amount, l.currency, true) : '–'}</Money>
                        {l.fee > 0 && <span className="row-sub num">fee {money(l.fee, l.kind === 'fund-usd' ? 'NGN' : l.currency, true)}</span>}
                      </td>
                      <td className="hide-sm muted clamp">{l.note}</td>
                      <td className="hide-sm">
                        <span className={`pill${l.actor.startsWith('key:') ? ' pill--agent' : ''}`}>{l.actor.replace(/^key:/, '')}</span>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Card>
      )}

      {tab === 'changes' && (
        <Card>
          <Rows className="timeline">
            {data.activity.map((a) => (
              <li key={a.id}>
                <span className={`tl-dot${a.actor.startsWith('key:') ? ' tl-dot--agent' : ''}`} aria-hidden="true" />
                <span className="tl-text">{hideIn(a.summary)}</span>
                <span className="tl-meta">
                  <span className={`pill${a.actor.startsWith('key:') ? ' pill--agent' : ''}`}>{a.actor.replace(/^key:/, '')}</span>
                  {ago(a.at)}
                </span>
              </li>
            ))}
          </Rows>
        </Card>
      )}
    </div>
  )
}
