import { useEffect, useRef } from 'react'
import type { Account } from '../../api/types'
import { Money } from '../../ui/Bits'
import { CardArt } from '../../ui/BankCard'
import Icon from '../../ui/Icon'
import { ago, ngn, usd } from '../../lib/format'
import { useMail } from '../../state/useMail'
import { KIND, amount, fullDate } from './labels'

/**
 * Accounts as the cards in your wallet. The card is the picture you recognise; the balance sits under it in
 * plain text, dated, because a statement balance is only true for the day it was printed.
 */
export function CardRail({ accounts, selected, onSelect, onAdd }: {
  accounts: Account[] | null
  selected?: string
  onSelect: (id: string) => void
  onAdd?: () => void
}) {
  const rail = useRef<HTMLUListElement>(null)

  // On phones the rail scrolls: keep the chosen card in view without moving the page.
  useEffect(() => {
    const ul = rail.current
    const el = ul?.querySelector<HTMLElement>('[aria-pressed="true"]')?.closest('li')
    if (!ul || !el || ul.scrollWidth <= ul.clientWidth) return
    const calm = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    ul.scrollTo({ left: el.offsetLeft - (ul.clientWidth - el.clientWidth) / 2, behavior: calm ? 'auto' : 'smooth' })
  }, [selected])

  if (!accounts) {
    return (
      <ul className="cards" aria-label="Loading your accounts" aria-busy="true">
        {[0, 1, 2, 3].map((i) => (
          <li key={i}>
            <span className="bankcard-ghost" />
            <span className="bankcard-ghost-line" />
          </li>
        ))}
      </ul>
    )
  }

  return (
    <ul className="cards" ref={rail} aria-label="Your accounts">
      {accounts.map((a) => {
        const on = a.id === selected
        return (
          <li key={a.id}>
            <button type="button" className={`bankcard${on ? ' is-on' : ''}`} aria-pressed={selected === undefined ? undefined : on} onClick={() => onSelect(a.id)}>
              <span className="bankcard-face">
                <CardArt account={a} />
                {on && (
                  <span className="bankcard-tick" aria-hidden="true">
                    <Icon name="check" size={14} stroke={2.6} />
                  </span>
                )}
              </span>
              <span className="bankcard-caption">
                <span className="bankcard-name">
                  {a.name}
                  {a.mask && <span className="sr-only">, account ending {a.mask}</span>}
                </span>
                <Money className="bankcard-balance">{amount(a.balance, a.currency)}</Money>
                <span className="bankcard-date">{a.balanceAsOf ? `on ${fullDate(a.balanceAsOf)}` : 'No balance yet'}</span>
              </span>
            </button>
          </li>
        )
      })}
      {onAdd && (
        <li>
          <button type="button" className="bankcard bankcard--add" onClick={onAdd}>
            <span className="bankcard-face">
              <Icon name="plus" size={24} />
            </span>
            <span className="bankcard-caption">
              <span className="bankcard-name">Add account</span>
              <span className="bankcard-date">Bank, wallet or broker</span>
            </span>
          </button>
        </li>
      )}
    </ul>
  )
}

/** The Accounts section: the rail, a dated total, and what you can do with the chosen card. */
export default function Accounts({ accounts, selected, onSelect, onAdd, onEdit, onImport, onActivity }: {
  accounts: Account[] | null
  selected: string
  onSelect: (id: string) => void
  onAdd: () => void
  onEdit: (a: Account) => void
  onImport: () => void
  onActivity: () => void
}) {
  const list = accounts ?? []
  const chosen = list.find((a) => a.id === selected)
  const sum = (ccy: Account['currency']) => list.filter((a) => a.currency === ccy).reduce((s, a) => s + a.balance, 0)
  const oldest = list.map((a) => a.balanceAsOf).filter((d): d is string => !!d).sort()[0]

  return (
    <section className="accounts" aria-label="Accounts">
      <CardRail accounts={accounts} selected={selected} onSelect={(id) => onSelect(id === selected ? 'all' : id)} onAdd={list.length < 4 ? onAdd : undefined} />

      {accounts && list.length > 0 && (
        <div className="account-bar card">
          {chosen ? (
            <>
              <div className="account-bar-main">
                <span className="strong">{chosen.name}</span>
                <span className="muted small">
                  {KIND[chosen.kind]}
                  {chosen.mask ? ` · ends ${chosen.mask}` : ' · last 4 digits not added'}
                  {chosen.transactions > 0 && ` · ${chosen.transactions.toLocaleString()} transactions to ${fullDate(chosen.lastOn!)}`}
                </span>
              </div>
              <div className="row-actions">
                {chosen.transactions > 0 && (
                  <button type="button" className="btn btn--primary" onClick={onActivity}>
                    See activity
                  </button>
                )}
                <button type="button" className="btn" onClick={onImport}>
                  <Icon name="upload" size={16} /> Import statement
                </button>
                <button type="button" className="btn" onClick={() => onEdit(chosen)}>
                  <Icon name="pencil" size={15} /> Edit
                </button>
              </div>
            </>
          ) : (
            <>
              <div className="account-bar-main">
                <span className="strong">
                  <Money>{ngn(sum('NGN'))}</Money>
                  {sum('USD') !== 0 && (
                    <>
                      {' + '}
                      <Money>{usd(sum('USD'))}</Money>
                    </>
                  )}{' '}
                  across {list.length} account{list.length === 1 ? '' : 's'}
                </span>
                <span className="muted small">{oldest ? `The oldest balance is from ${fullDate(oldest)}.` : 'Import a statement to fill in the balances.'}</span>
              </div>
              <div className="row-actions">
                <button type="button" className="btn btn--primary" onClick={onImport}>
                  <Icon name="upload" size={16} stroke={2} /> Import statement
                </button>
                {list.length >= 4 && (
                  <button type="button" className="btn" onClick={onAdd}>
                    <Icon name="plus" size={16} /> Add account
                  </button>
                )}
              </div>
            </>
          )}
        </div>
      )}
      {accounts && list.length > 0 && <EmailLine />}
    </section>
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
