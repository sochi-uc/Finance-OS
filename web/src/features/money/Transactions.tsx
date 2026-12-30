import { useEffect, useRef, useState } from 'react'
import { api, ApiError } from '../../api/client'
import type { Currency, SpendCategory, Transaction, TransactionFilter, TransactionPage } from '../../api/types'
import { useApp, useSubmit } from '../../state/actions'
import { Card, Empty, Field, Money, Segmented } from '../../ui/Bits'
import Dialog, { FormDialog } from '../../ui/Dialog'
import { tone } from '../../lib/format'
import Icon from '../../ui/Icon'
import { Linger, useGlide } from '../../ui/motion'
import Select from '../../ui/Select'
import { WaitingRows } from '../../ui/Waiting'
import { useDragOnto, type Drop } from '../../ui/dragOnto'
import { OwedDialog, RepaidDialog, names } from './Owed'
import { stillOwed, useRepayments } from './useRepayments'
import { CATEGORY, CATEGORY_KEYS, fullDate, signedAmount, amount } from './labels'

const PAGE = 50

/**
 * Every imported line, newest first. Filters live in the parent so "Where it goes" on the overview can
 * open this list already filtered. Changing a category can teach Finance OS to file that payee the same
 * way from now on.
 */
export default function Transactions({ accountId, from, filter, onFilter, stamp, currency, onChanged }: {
  accountId?: string
  from?: string
  filter: TransactionFilter
  onFilter: (f: TransactionFilter) => void
  stamp: number
  currency: Currency
  onChanged: () => void
}) {
  const { toast } = useApp()
  const [page, setPage] = useState<TransactionPage | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [text, setText] = useState(filter.q ?? '')
  const [act, setAct] = useState<{ kind: 'category' | 'owed' | 'repaid' | 'menu'; txn: Transaction } | null>(null)
  const { list: repayments, reload } = useRepayments()
  const owed = stillOwed(repayments)
  const rows = useGlide<HTMLTableSectionElement>()
  const offset = filter.offset ?? 0
  const f = (v: number) => amount(v, currency)

  // Keep the search box in step when the overview opens this tab with a payee filled in.
  useEffect(() => setText(filter.q ?? ''), [filter.q])

  // Typing waits for a pause before asking the server; every keystroke would be a request.
  const debounce = useRef<ReturnType<typeof setTimeout>>(undefined)
  const onType = (v: string) => {
    setText(v)
    clearTimeout(debounce.current)
    debounce.current = setTimeout(() => onFilter({ ...filter, q: v.trim() || undefined, offset: 0 }), 280)
  }
  useEffect(() => () => clearTimeout(debounce.current), [])

  const [loading, setLoading] = useState(true)
  useEffect(() => {
    const c = new AbortController()
    setLoading(true)
    api
      .transactions({ ...filter, account: accountId, from, offset, limit: PAGE }, c.signal)
      .then((p) => {
        setPage(p)
        setError(null)
      })
      .catch((err: Error) => {
        if (err.name !== 'AbortError') setError(err.message)
      })
      .finally(() => {
        if (!c.signal.aborted) setLoading(false)
      })
    return () => c.abort()
  }, [filter, accountId, from, offset, stamp])

  // What can be done with a payment: the pane shows these while it is held, and a tap on it lists them.
  const dropsFor = (t: Transaction): Drop[] => {
    const mine = repayments?.find((r) => r.transactionId === t.id)
    return [
      ...(t.amount < 0 && !mine ? [{ key: 'owed', icon: 'repeat', label: 'To be paid back', note: 'Say who owes you' }] : []),
      ...(mine && !mine.paidOn ? [{ key: 'settle', icon: 'check', label: 'Paid back', note: `${mine.person} has paid` }] : []),
      ...(t.amount > 0 && owed.length > 0 ? [{ key: 'repaid', icon: 'check', label: 'Paid me back', note: 'Tick off what it was for' }] : []),
      ...(t.category !== 'self' ? [{ key: 'own', icon: 'swap', label: 'My own money', note: 'Moved, not spent' }] : []),
      { key: 'category', icon: 'tag', label: 'Category', note: CATEGORY[t.category] },
    ]
  }
  const attempt = async (fn: () => Promise<unknown>, said: string) => {
    try {
      await fn()
      toast(said, 'success')
      void reload()
      onChanged()
    } catch (err) {
      toast((err as Error).message, 'error')
    }
  }
  const choose = (key: string, t: Transaction) => {
    if (key === 'own') return void attempt(() => api.recategorise(t.id, 'self', false), 'Counted as your own money, not spending')
    const mine = repayments?.find((r) => r.transactionId === t.id)
    if (key === 'settle' && mine) return void attempt(() => api.markRepaid(mine.id, true), `${mine.person} paid you back`)
    setAct({ kind: key as 'category' | 'owed' | 'repaid', txn: t })
  }
  const drag = useDragOnto<Transaction>({
    dropsFor,
    onDrop: choose,
    preview: (t) => (
      <>
        <span className="strong">{t.counterparty}</span> <Money>{signedAmount(t.amount, currency)}</Money>
      </>
    ),
  })

  const set = (patch: TransactionFilter) => onFilter({ ...filter, ...patch, offset: 0 })
  const filtered = !!(filter.q || filter.category || filter.direction)

  return (
    <Card className="card--flush">
      <div className="txn-tools">
        <label className="txn-search">
          <Icon name="search" size={16} className="muted" />
          <input className="input" type="search" enterKeyHint="search" placeholder="Search payments" value={text} onChange={(e) => onType(e.target.value)} aria-label="Search transactions" />
        </label>
        <Select<SpendCategory | ''>
          label="Category"
          value={filter.category ?? ''}
          onChange={(v) => set({ category: v || undefined })}
          options={[{ value: '', label: 'All categories' }, ...CATEGORY_KEYS.map((k) => ({ value: k, label: CATEGORY[k] }))]}
        />
        <Segmented<'all' | 'in' | 'out'>
          label="Direction"
          value={filter.direction ?? 'all'}
          onChange={(v) => set({ direction: v === 'all' ? undefined : v })}
          options={[
            { value: 'all', label: 'All' },
            { value: 'in', label: 'In' },
            { value: 'out', label: 'Out' },
          ]}
        />
        {filtered && (
          <button type="button" className="link-btn" onClick={() => onFilter({})}>
            Clear
          </button>
        )}
      </div>

      {error && (
        <p className="form-error pad" role="alert">
          {error}
        </p>
      )}

      {!page ? (
        !error && <WaitingRows rows={8} label="Loading transactions" />
      ) : page.total === 0 ? (
        <Empty icon="search" title="Nothing matches" body={filtered ? 'Try a different search or category.' : 'No transactions in this period.'} />
      ) : (
        <>
          <p className="txn-summary small">
            <span className="strong">{page.total.toLocaleString()}</span> transaction{page.total === 1 ? '' : 's'}
            <span aria-hidden="true">·</span>
            <Money className="tone-gain">{f(page.sumIn)} in</Money>
            <span aria-hidden="true">·</span>
            <Money>{f(page.sumOut)} out</Money>
          </p>
          <div className="table-wrap" aria-busy={loading}>
            <table className="table txn-table">
              <thead>
                <tr>
                  <th scope="col">Date</th>
                  <th scope="col">Description</th>
                  <th scope="col">Category</th>
                  <th scope="col" className="r">
                    Amount
                  </th>
                  <th scope="col" className="r txn-balance">
                    Balance
                  </th>
                </tr>
              </thead>
              <tbody ref={rows}>
                {page.items.map((t) => {
                  const mine = repayments?.find((r) => r.transactionId === t.id)
                  return (
                  <tr key={t.id} className={drag.heldItem?.id === t.id ? 'is-held' : undefined} onPointerDown={(e) => drag.start(e, t)}>
                    <td className="nowrap muted">{fullDate(t.postedOn)}</td>
                    <td className="txn-desc">
                      <span className="row-title">
                        <button type="button" className="txn-open" onClick={() => !drag.wasDragged() && setAct({ kind: 'menu', txn: t })}>
                          {t.counterparty}
                        </button>
                        {mine && <span className={`pill txn-alert pill--${mine.paidOn ? 'gain' : 'warn'}`}>{mine.paidOn ? `${mine.person} paid` : `${mine.person} owes you`}</span>}
                        {t.fromAlert && (
                          <span className="pill txn-alert" title="Read from an alert email. The next statement confirms it.">
                            alert
                          </span>
                        )}
                      </span>
                      <span className="row-sub" title={t.narration}>
                        {t.narration}
                      </span>
                    </td>
                    <td>
                      <button type="button" className={`chip-btn txn-cat${t.categorySource === 'manual' ? ' is-manual' : ''}`} data-no-drag onClick={() => setAct({ kind: 'category', txn: t })} title="Change category">
                        {CATEGORY[t.category]}
                        {t.categorySource !== 'rule' && <Icon name="check" size={12} stroke={2.2} />}
                      </button>
                    </td>
                    <td className={`r nowrap strong${tone(t.amount) === 'gain' ? ' tone-gain' : ''}`}>
                      <Money>{signedAmount(t.amount, currency)}</Money>
                    </td>
                    <td className="r nowrap muted txn-balance">{t.balance == null ? '' : <Money>{f(t.balance)}</Money>}</td>
                  </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
          <nav className="pager" aria-label="Pages">
            <span className="muted small">
              {offset + 1}–{Math.min(offset + PAGE, page.total)} of {page.total.toLocaleString()}
            </span>
            <div className="row-actions">
              <button type="button" className="btn btn--sm" disabled={offset === 0} onClick={() => onFilter({ ...filter, offset: Math.max(0, offset - PAGE) })}>
                Newer
              </button>
              <button type="button" className="btn btn--sm" disabled={offset + PAGE >= page.total} onClick={() => onFilter({ ...filter, offset: offset + PAGE })}>
                Older
              </button>
            </div>
          </nav>
        </>
      )}

      {drag.layer}

      <Linger item={act}>
        {({ kind, txn }) => {
          const close = () => setAct(null)
          const done = () => {
            void reload()
            onChanged()
          }
          if (kind === 'owed') return <OwedDialog payment={txn} people={names(repayments)} onClose={close} onDone={done} />
          if (kind === 'repaid') return <RepaidDialog payment={txn} owed={owed} onClose={close} onDone={done} />
          if (kind === 'menu') {
            return (
              <Dialog open size="sm" onClose={close} title={txn.counterparty} subtitle={`${signedAmount(txn.amount, currency)} · ${fullDate(txn.postedOn)}`}>
                <ul className="rows add-rows">
                  {dropsFor(txn).map((d) => (
                    <li key={d.key}>
                      <button
                        type="button"
                        className="row"
                        onClick={() => {
                          close()
                          choose(d.key, txn)
                        }}
                      >
                        <span className="add-icon" aria-hidden="true">
                          <Icon name={d.icon} size={19} />
                        </span>
                        <span className="row-main">
                          <span className="row-title">{d.label}</span>
                          <span className="row-sub">{d.note}</span>
                        </span>
                      </button>
                    </li>
                  ))}
                </ul>
              </Dialog>
            )
          }
          return (
            <CategoryDialog
              txn={txn}
              onClose={close}
              onDone={(message) => {
                toast(message, 'success')
                onChanged()
              }}
            />
          )
        }}
      </Linger>
    </Card>
  )
}

function CategoryDialog({ txn, onClose, onDone }: { txn: Transaction; onClose: () => void; onDone: (message: string) => void }) {
  const { toast } = useApp()
  const [category, setCategory] = useState<SpendCategory>(txn.category)
  const [remember, setRemember] = useState(true)
  const { busy, errors, submit } = useSubmit()
  const canRemember = txn.counterparty.replace(/[^a-z]/gi, '').length >= 3

  return (
    <FormDialog
      open
      size="sm"
      onClose={onClose}
      title="Change category"
      subtitle={`${txn.counterparty} · ${fullDate(txn.postedOn)}`}
      submitLabel="Save"
      busy={busy}
      canSubmit={category !== txn.category || (remember && canRemember)}
      onSubmit={() =>
        submit(async () => {
          try {
            const r = await api.recategorise(txn.id, category, remember && canRemember)
            const others = r.alsoUpdated > 0 ? ` and ${r.alsoUpdated} more like it` : ''
            onDone(`Filed as ${CATEGORY[category]}${others}`)
            onClose()
            return true
          } catch (err) {
            if (err instanceof ApiError && err.problem?.errors) throw err
            toast((err as Error).message, 'error')
            return false
          }
        })
      }
    >
      <Field label="Category" error={errors.category}>
        <Select label="Category" value={category} onChange={setCategory} options={CATEGORY_KEYS.map((k) => ({ value: k, label: CATEGORY[k] }))} />
      </Field>
      {canRemember && (
        <label className="check">
          <input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} />
          <span>
            Always file <strong>{txn.counterparty}</strong> this way, including past payments
          </span>
        </label>
      )}
    </FormDialog>
  )
}
