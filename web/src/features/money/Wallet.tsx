import { useEffect, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react'
import { api } from '../../api/client'
import type { Account, Transaction } from '../../api/types'
import { ago, ngn, usd } from '../../lib/format'
import { isHidden, last4 } from '../../lib/privacy'
import { useApp } from '../../state/actions'
import { useMail } from '../../state/useMail'
import { BANKING_EVENT } from '../../state/usePortfolio'
import { CardArt, cardTint } from '../../ui/BankCard'
import { Money } from '../../ui/Bits'
import Icon from '../../ui/Icon'
import { Linger, seen } from '../../ui/motion'
import { AccountDialog, ImportDialog } from './dialogs'
import { KIND, amount, fullDate, monthYear, shortDate, signedAmount } from './labels'

/**
 * Accounts as a wallet. Every card peeks out of the stack with its name and amount beside it; the one you
 * pick slides open and the rest make room. The stack never changes height, so nothing below it moves.
 */

const FRONT = 'fos.card'

function remembered(): string | null {
  try {
    return localStorage.getItem(FRONT)
  } catch {
    return null
  }
}

type Open = { kind: 'import'; account?: string } | { kind: 'account'; account?: Account } | null

export default function Wallet({ accounts, onActivity }: { accounts: Account[] | null; onActivity: (accountId: string) => void }) {
  const [picked, setPicked] = useState<string | null>(remembered)
  const [dialog, setDialog] = useState<Open>(null)
  const list = accounts ?? []
  const front = Math.max(0, list.findIndex((a) => a.id === picked))
  const chosen = list[front]
  const detail = useCardDetail(chosen)
  const numbers = useNumbers(chosen)
  const hits = useRef<(HTMLButtonElement | null)[]>([])

  const pick = (i: number) => {
    const a = list[i]
    if (!a) return
    setPicked(a.id)
    try {
      localStorage.setItem(FRONT, a.id)
    } catch {
      /* storage disabled: the first card opens next time */
    }
  }

  // Up and down walk through the cards, the way they lie in the stack.
  const onKey = (e: KeyboardEvent, i: number) => {
    const to = e.key === 'ArrowDown' ? i + 1 : e.key === 'ArrowUp' ? i - 1 : e.key === 'Home' ? 0 : e.key === 'End' ? list.length - 1 : -1
    if (to < 0 || to >= list.length) return
    e.preventDefault()
    pick(to)
    hits.current[to]?.focus({ preventScroll: true })
  }

  const sum = (ccy: Account['currency']) => list.filter((a) => a.currency === ccy).reduce((s, a) => s + a.balance, 0)
  const changed = () => window.dispatchEvent(new Event(BANKING_EVENT))
  const edit = () => setDialog({ kind: 'account', account: chosen })
  const actions = chosen && (
    <CardActions
      account={chosen}
      onActivity={() => onActivity(chosen.id)}
      onImport={() => setDialog({ kind: 'import', account: chosen.id })}
      onEdit={edit}
    />
  )
  const numberLines = chosen && <Numbers account={chosen} numbers={numbers} onAdd={edit} />

  return (
    <section className="wallet" aria-labelledby="wallet-title" aria-busy={!accounts} style={{ '--tint': chosen ? cardTint(chosen) : undefined } as CSSProperties}>
      <header className="wallet-head">
        <div>
          <h2 className="section-title" id="wallet-title">
            Your accounts
          </h2>
          {list.length > 0 && (
            <p className="muted">
              <Money intro>{ngn(sum('NGN'))}</Money>
              {sum('USD') !== 0 && (
                <>
                  {' + '}
                  <Money>{usd(sum('USD'))}</Money>
                </>
              )}{' '}
              in {list.length === 1 ? '1 account' : `${list.length} accounts`}
            </p>
          )}
        </div>
        <button type="button" className={`btn${accounts && !chosen ? ' btn--primary' : ''}`} onClick={() => setDialog({ kind: 'account' })} aria-label="Add account">
          <Icon name="plus" size={16} />
          <span>
            Add<span className="hide-sm"> account</span>
          </span>
        </button>
      </header>

      {accounts && !chosen ? (
        <div className="wallet-none">
          <p>Add your bank, wallet or broker, then import a statement to see where the money goes.</p>
        </div>
      ) : (
        <div className="wallet-body">
          {chosen ? (
            <ul ref={seen} className="stack" style={{ '--n': list.length } as CSSProperties}>
              {list.map((a, i) => {
                const on = i === front
                return (
                  <li key={a.id} className={`stack-item${on ? ' is-front' : ''}`} style={{ '--i': i, '--down': i > front ? 1 : 0 } as CSSProperties}>
                    <button
                      type="button"
                      className="stack-hit"
                      aria-pressed={on}
                      ref={(el) => {
                        hits.current[i] = el
                      }}
                      onClick={() => pick(i)}
                      onKeyDown={(e) => onKey(e, i)}
                    >
                      <span className="stack-card">
                        <CardArt account={a} />
                      </span>
                      <span className="stack-line">
                        <span className="stack-id">
                          <span className="stack-name">{a.name}</span>
                          <span className="stack-when">{a.balanceAsOf ? fullDate(a.balanceAsOf) : 'No balance yet'}</span>
                          {a.mask && <span className="sr-only">account ending {isHidden() ? 'hidden' : a.mask}</span>}
                        </span>
                        <Money className="stack-amount">{amount(a.balance, a.currency)}</Money>
                      </span>
                    </button>
                    {on && (
                      <div className="stack-open">
                        {/* The button above already says all this, so it is only for the eye. */}
                        <div aria-hidden="true">
                          <span className="stack-name">{a.name}</span>
                          <Money className="stack-figure">{amount(a.balance, a.currency)}</Money>
                          <span className="stack-when">{a.balanceAsOf ? `Balance on ${fullDate(a.balanceAsOf)}` : 'No balance yet'}</span>
                          {!a.hasNumber && (
                            <span className="stack-when stack-kind">
                              {KIND[a.kind]}
                              {a.mask ? ` ending ${last4(a.mask)}` : ''}
                            </span>
                          )}
                        </div>
                        {numberLines}
                        {actions}
                      </div>
                    )}
                  </li>
                )
              })}
            </ul>
          ) : (
            <div className="stack stack--wait" style={{ '--n': 4 } as CSSProperties} role="status" aria-label="Loading your accounts">
              {[0, 1, 2, 3].map((i) => (
                <span key={i} className="stack-item" style={{ '--i': i, '--down': i > 0 ? 1 : 0 } as CSSProperties}>
                  <span className="stack-card" />
                </span>
              ))}
            </div>
          )}

          <div className="wallet-panel">
            {numberLines}
            {chosen && <CardDetail account={chosen} detail={detail} />}
            {actions}
          </div>
        </div>
      )}

      {list.length > 0 && <EmailLine />}

      <Linger item={dialog}>
        {(d) =>
          d.kind === 'import' ? (
            <ImportDialog accounts={list} preselect={d.account} onClose={() => setDialog(null)} onDone={changed} />
          ) : (
            <AccountDialog account={d.account} onClose={() => setDialog(null)} onDone={changed} />
          )
        }
      </Linger>
    </section>
  )
}

interface Numbers {
  number: string
  chn: string
  depositNumber: string
  depositBank: string
}

/** The open card's numbers. Asked for as it opens, because a phone only lets a tap copy what is already there. */
function useNumbers(account: Account | undefined): Numbers | null {
  const [got, setGot] = useState<{ of: Account; numbers: Numbers } | null>(null)
  useEffect(() => {
    if (!account?.hasNumber) return
    const c = new AbortController()
    api.accountNumber(account.id, c.signal).then((numbers) => setGot({ of: account, numbers }), () => {})
    return () => c.abort()
  }, [account])
  return account?.hasNumber && got?.of.id === account.id ? got.numbers : null
}

/** The account number with a button to copy it. For a broker these are the CSCS and clearing house numbers. */
function Numbers({ account, numbers, onAdd }: { account: Account; numbers: Numbers | null; onAdd: () => void }) {
  const { toast } = useApp()
  const broker = account.kind === 'broker'
  if (!account.hasNumber) {
    return (
      <div className="card-numbers">
        <button type="button" className="link-btn" onClick={onAdd}>
          <Icon name="plus" size={14} /> {broker ? 'Add your CSCS number' : 'Add account number'}
        </button>
      </div>
    )
  }
  const lines = [
    // Paying in comes first: it is the one you reach for.
    ...(numbers?.depositNumber ? [{ label: numbers.depositBank ? `Pay in, ${numbers.depositBank}` : 'Pay in', value: numbers.depositNumber }] : []),
    ...(!numbers || numbers.number ? [{ label: broker ? 'CSCS' : 'Account number', value: numbers?.number ?? '' }] : []),
    ...(numbers?.chn ? [{ label: 'CHN', value: numbers.chn }] : []),
  ]
  return (
    <dl className="card-numbers">
      {lines.map((l) => (
        <div key={l.label}>
          <dt>{l.label}</dt>
          <dd>
            <span className="num">{!numbers ? <span className="ghost" /> : isHidden() ? '••••' : l.value}</span>
            <button
              type="button"
              className="btn btn--sm"
              disabled={!l.value}
              aria-label={`Copy the ${account.name} ${l.label}`}
              onClick={() => navigator.clipboard.writeText(l.value).then(() => toast(`${account.name} ${l.label === 'CHN' ? 'CHN' : l.label.startsWith('Pay in') ? 'paying-in number' : 'number'} copied`, 'success'), () => toast('Couldn’t copy it', 'error'))}
            >
              <Icon name="copy" size={14} /> <span>Copy</span>
            </button>
          </dd>
        </div>
      ))}
    </dl>
  )
}

/** Shown beside the open card on a wide screen and under the stack on a narrow one; CSS shows one of the two. */
function CardActions({ account, onActivity, onImport, onEdit }: { account: Account; onActivity: () => void; onImport: () => void; onEdit: () => void }) {
  const has = account.transactions > 0
  return (
    <div className="card-actions">
      {has && (
        <button type="button" className="btn btn--primary" onClick={onActivity}>
          See activity
        </button>
      )}
      <button type="button" className={`btn${has ? '' : ' btn--primary'}`} onClick={onImport}>
        <Icon name="upload" size={16} /> Import
      </button>
      <button type="button" className="btn" onClick={onEdit}>
        <Icon name="pencil" size={15} /> Edit
      </button>
    </div>
  )
}

// ------------------------------------------------------------------ what the open card did lately

interface Detail {
  latest: Transaction[]
  in: number
  out: number
}

/** The open card's last month and newest lines. Cards already looked at come back at once. */
function useCardDetail(account: Account | undefined): Detail | null {
  const cache = useRef(new Map<string, Detail>())
  const [, bump] = useState(0)
  const key = account?.lastOn ? `${account.id}:${account.lastOn}:${account.transactions}:${account.balance}` : null
  const id = account?.id
  const lastOn = account?.lastOn

  useEffect(() => {
    if (!key || !id || !lastOn || cache.current.has(key)) return
    const c = new AbortController()
    Promise.all([api.transactions({ account: id, limit: 5 }, c.signal), api.cashflow({ account: id, from: `${lastOn.slice(0, 7)}-01` }, c.signal)]).then(
      ([page, flow]) => {
        cache.current.set(key, { latest: page.items, in: flow.totals.in, out: flow.totals.out })
        bump((n) => n + 1)
      },
      () => {}, // the balance is already on screen; the next change or visit tries again
    )
    return () => c.abort()
  }, [key, id, lastOn])

  return key ? (cache.current.get(key) ?? null) : null
}

function CardDetail({ account, detail }: { account: Account; detail: Detail | null }) {
  if (!account.lastOn) {
    return (
      <div className="panel-none">
        <h3 className="strong">Nothing imported yet</h3>
        <p>Import a statement and what came in, what went out and the latest payments show up here.</p>
        <a className="link-btn" href="#/settings/email">
          Or follow your bank emails <Icon name="right" size={14} />
        </a>
      </div>
    )
  }
  const f = (v: number) => amount(v, account.currency)
  return (
    <div key={account.id} className="panel-in">
      <dl className="in-out">
        <div>
          <dt>In, {monthYear(account.lastOn)}</dt>
          <dd>{detail ? <Money className="tone-gain">{f(detail.in)}</Money> : <span className="ghost" />}</dd>
        </div>
        <div>
          <dt>Out</dt>
          <dd>{detail ? <Money>{f(detail.out)}</Money> : <span className="ghost" />}</dd>
        </div>
      </dl>
      <ul className="lines">
        {detail
          ? detail.latest.map((t) => (
              <li key={t.id}>
                <span className="lines-when num">{shortDate(t.postedOn)}</span>
                <span className="lines-who">{t.counterparty}</span>
                <Money className={t.amount > 0 ? 'tone-gain' : ''}>{signedAmount(t.amount, account.currency)}</Money>
              </li>
            ))
          : Array.from({ length: Math.min(5, account.transactions) }, (_, i) => (
              <li key={i}>
                <span className="ghost ghost--line" />
              </li>
            ))}
      </ul>
    </div>
  )
}

/** Whether these balances keep themselves up to date, and the way to make them. */
function EmailLine() {
  const { view } = useMail()
  if (!view) return null
  const { mail } = view
  const locked = mail.banks.reduce((s, b) => s + b.locked, 0)
  return (
    <a className="mail-line" href="#/settings/email">
      <span className={`mail-dot${mail.status === 'off' ? ' is-off' : mail.status === 'reconnect' || mail.problem || locked ? ' is-warn' : ''}`} aria-hidden="true" />
      <span>
        {mail.status === 'off'
          ? 'These balances only change when you import. Connect Gmail and they follow your bank alerts.'
          : mail.status === 'reconnect'
            ? 'Bank emails stopped: Google needs your permission again.'
            : mail.progress
              ? 'Reading your bank emails now…'
              : locked
                ? `Following your bank emails. ${locked} statement${locked === 1 ? ' needs a' : 's need a'} password.`
                : `Following your bank emails${mail.checkedAt ? `, checked ${ago(mail.checkedAt)}` : ''}.`}
      </span>
      <Icon name="right" size={16} />
    </a>
  )
}
