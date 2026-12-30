import { useRef, useState } from 'react'
import { api, ApiError } from '../../api/client'
import type { Repayment, Transaction } from '../../api/types'
import { parseAmount, typed } from '../../lib/format'
import { useApp, useSubmit } from '../../state/actions'
import { Card, Field, Money } from '../../ui/Bits'
import Dialog, { FormDialog } from '../../ui/Dialog'
import Icon from '../../ui/Icon'
import { AmountInput } from '../../ui/inputs'
import { Linger } from '../../ui/motion'
import { amount, fullDate, shortDate } from './labels'
import { stillOwed, useRepayments } from './useRepayments'

type Open = { payment?: Transaction; item?: Repayment }

/** Who owes you, person by person. Payments land here when you drag them onto "To be paid back". */
export default function Owed() {
  const { toast } = useApp()
  const { list, reload } = useRepayments()
  const [open, setOpen] = useState<Open | null>(null)
  const owed = stillOwed(list)
  const paid = (list ?? []).filter((r) => r.paidOn)
  const people = [...new Set(owed.map((r) => r.person.toLowerCase()))].map((key) => {
    const items = owed.filter((r) => r.person.toLowerCase() === key)
    return { name: items[0]!.person, items }
  })

  const mark = async (r: Repayment, done: boolean) => {
    try {
      await api.markRepaid(r.id, done)
      toast(done ? `${r.person} paid you back` : `Back on ${r.person}’s list`, 'success')
      await reload()
    } catch (err) {
      toast((err as Error).message, 'error')
    }
  }

  return (
    <section className="owed" aria-labelledby="owed-title">
      <header className="section-head">
        <div>
          <h2 className="section-title" id="owed-title">
            Owed to you
          </h2>
          <p className="muted">Hold a payment in Activity and drag it onto “To be paid back”</p>
        </div>
        <button type="button" className="btn" onClick={() => setOpen({})} aria-label="Add money someone owes you">
          <Icon name="plus" size={16} /> Add
        </button>
      </header>

      {list && owed.length === 0 && (
        <Card>
          <p className="muted">Nobody owes you anything right now.</p>
        </Card>
      )}
      {people.length > 0 && (
        <div className="owed-people">
          {people.map((p) => (
            <Card key={p.name} title={p.name} action={<Totals items={p.items} />}>
              <ul className="rows">
                {p.items.map((r) => (
                  <li key={r.id} className="owed-row">
                    <button type="button" className="row" onClick={() => setOpen({ item: r })} aria-label={`Edit ${r.what}, owed by ${r.person}`}>
                      <span className="row-main">
                        <span className="row-title">{r.what}</span>
                        <span className="row-sub">
                          {shortDate(r.on)}
                          {r.note && ` · ${r.note}`}
                        </span>
                      </span>
                      <Money className="row-title">{amount(r.amount, r.currency)}</Money>
                    </button>
                    <button type="button" className="btn btn--sm" onClick={() => void mark(r, true)} aria-label={`${r.person} paid back ${r.what}`}>
                      <Icon name="check" size={14} stroke={2.2} /> Paid
                    </button>
                  </li>
                ))}
              </ul>
            </Card>
          ))}
        </div>
      )}
      {paid.length > 0 && (
        <details className="fallback">
          <summary>Paid back ({paid.length})</summary>
          <ul className="rows">
            {paid.slice(0, 20).map((r) => (
              <li key={r.id} className="row row--static">
                <span className="row-main">
                  <span className="row-title">{r.what}</span>
                  <span className="row-sub">
                    {r.person}, {shortDate(r.paidOn!)}
                  </span>
                </span>
                <Money>{amount(r.amount, r.currency)}</Money>
                <button type="button" className="link-btn" onClick={() => void mark(r, false)}>
                  Undo
                </button>
              </li>
            ))}
          </ul>
        </details>
      )}

      <Linger item={open}>{(o) => <OwedDialog payment={o.payment} item={o.item} people={names(list)} onClose={() => setOpen(null)} onDone={() => void reload()} />}</Linger>
    </section>
  )
}

function Totals({ items }: { items: Repayment[] }) {
  return (
    <span className="strong">
      {(['NGN', 'USD'] as const)
        .map((ccy) => ({ ccy, sum: items.filter((r) => r.currency === ccy).reduce((s, r) => s + r.amount, 0) }))
        .filter((t) => t.sum > 0)
        .map((t, i) => (
          <span key={t.ccy}>
            {i > 0 && ' + '}
            <Money>{amount(t.sum, t.ccy)}</Money>
          </span>
        ))}
    </span>
  )
}

/** Everyone you've named before, most recent first, to pick with one tap. */
export function names(list: Repayment[] | null): string[] {
  const seen = new Map<string, string>()
  for (const r of list ?? []) if (!seen.has(r.person.toLowerCase())) seen.set(r.person.toLowerCase(), r.person)
  return [...seen.values()].slice(0, 8)
}

/** Who is paying this back, and how much. For a payment, for something typed in by hand, or to change either. */
export function OwedDialog({ payment, item, people, onClose, onDone }: { payment?: Transaction; item?: Repayment; people: string[]; onClose: () => void; onDone: () => void }) {
  const { toast } = useApp()
  const full = payment ? Math.abs(payment.amount) : undefined
  const [person, setPerson] = useState(item?.person ?? '')
  const [owes, setOwes] = useState(item ? typed(item.amount) : full ? typed(full) : '')
  const [what, setWhat] = useState('')
  const [note, setNote] = useState(item?.note ?? '')
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  const by = parseAmount(owes)

  const attempt = async (fn: () => Promise<unknown>, said: string) => {
    try {
      await fn()
      toast(said, 'success')
      onDone()
      onClose()
      return true
    } catch (err) {
      if (err instanceof ApiError && err.problem?.errors) throw err
      toast((err as Error).message, 'error')
      return false
    }
  }

  return (
    <FormDialog
      open
      size="sm"
      onClose={onClose}
      title={item ? item.what : 'Who is paying you back?'}
      subtitle={payment ? `${payment.counterparty} · ${fullDate(payment.postedOn)}` : item ? fullDate(item.on) : undefined}
      submitLabel="Save"
      busy={busy}
      canSubmit={person.trim().length > 0 && by > 0 && (!!payment || !!item || what.trim().length > 0)}
      initialFocus={first}
      onSubmit={() =>
        submit(() => {
          const body = { person: person.trim(), amount: by, note: note.trim() || undefined }
          return attempt(
            () => (item ? api.updateRepayment(item.id, body) : api.addRepayment(payment ? { ...body, transactionId: payment.id } : { ...body, what: what.trim() })),
            item ? 'Saved' : `${person.trim()} is on your list`,
          )
        })
      }
    >
      <Field label="Name" error={errors.person}>
        <input ref={first} className="input" value={person} onChange={(e) => setPerson(e.target.value)} placeholder="Mum" maxLength={60} autoComplete="off" />
      </Field>
      {people.length > 0 && (
        <div className="owed-names" role="group" aria-label="People you’ve named before">
          {people.map((p) => (
            <button key={p} type="button" className={`chip-btn${p.toLowerCase() === person.trim().toLowerCase() ? ' is-on' : ''}`} aria-pressed={p.toLowerCase() === person.trim().toLowerCase()} onClick={() => setPerson(p)}>
              {p}
            </button>
          ))}
        </div>
      )}
      {!payment && !item && (
        <Field label="What for" error={errors.what}>
          <input className="input" value={what} onChange={(e) => setWhat(e.target.value)} placeholder="Lunch" maxLength={160} />
        </Field>
      )}
      <Field label="How much" hint={full ? 'Change it if they only owe you part.' : undefined} error={errors.amount}>
        <AmountInput sign={item?.currency === 'USD' ? '$' : '₦'} value={owes} onChange={setOwes} />
      </Field>
      <Field label="Note" hint="Optional" error={errors.note}>
        <input className="input" value={note} onChange={(e) => setNote(e.target.value)} maxLength={160} />
      </Field>
      {item && (
        <button type="button" className="btn btn--ghost btn--danger-text" onClick={() => void attempt(() => api.removeRepayment(item.id), 'Taken off the list')}>
          Take off the list
        </button>
      )}
    </FormDialog>
  )
}

/** Money came in: which of the things you're owed was it for? */
export function RepaidDialog({ payment, owed, onClose, onDone }: { payment: Transaction; owed: Repayment[]; onClose: () => void; onDone: () => void }) {
  const { toast } = useApp()
  // The same amount is most likely the one.
  const list = [...owed].sort((a, b) => Math.abs(a.amount - payment.amount) - Math.abs(b.amount - payment.amount))
  return (
    <Dialog open size="sm" onClose={onClose} title="What was paid back?" subtitle={`${payment.counterparty} · ${fullDate(payment.postedOn)}`}>
      <ul className="rows">
        {list.map((r) => (
          <li key={r.id}>
            <button
              type="button"
              className="row"
              onClick={async () => {
                try {
                  await api.markRepaid(r.id, true)
                  toast(`${r.person} paid you back`, 'success')
                  onDone()
                  onClose()
                } catch (err) {
                  toast((err as Error).message, 'error')
                }
              }}
            >
              <span className="row-main">
                <span className="row-title">{r.person}</span>
                <span className="row-sub">
                  {r.what}, {shortDate(r.on)}
                </span>
              </span>
              <Money className="row-title">{amount(r.amount, r.currency)}</Money>
            </button>
          </li>
        ))}
      </ul>
    </Dialog>
  )
}
