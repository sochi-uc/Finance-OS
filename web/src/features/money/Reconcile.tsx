import { useState } from 'react'
import { api } from '../../api/client'
import type { Account, CashCheck, Currency, Reconcile as Report } from '../../api/types'
import { useApp } from '../../state/actions'
import { Card, Money } from '../../ui/Bits'
import Icon from '../../ui/Icon'
import { KIND, amount, fullDate, monthYear } from './labels'
import { hideIn, last4 } from '../../lib/privacy'

/**
 * "Can I trust these numbers?" Checks first (what needs doing), then the cash figure against the
 * accounts, then each account's coverage, then the import log as the audit trail.
 */
export default function Reconcile({ report, accounts, onAdd, onEdit, onImport, onChanged }: {
  report: Report
  accounts: Account[]
  onAdd: () => void
  onEdit: (a: Account) => void
  onImport: () => void
  onChanged: () => void
}) {
  const { run, toast, open } = useApp()
  const [busy, setBusy] = useState(false)
  const byId = new Map(accounts.map((a) => [a.id, a]))

  const sync = async (ccy: Currency, check: CashCheck) => {
    const ok = await run(() =>
      api.balances(ccy === 'NGN' ? { ngnCash: check.inAccounts, note: 'Matched to bank accounts' } : { usdCash: check.inAccounts, note: 'Matched to bank accounts' }),
    )
    if (ok) {
      toast(`${ccy === 'NGN' ? 'Naira' : 'Dollar'} cash set to ${amount(check.inAccounts, ccy)}`, 'success')
      onChanged()
    }
  }

  const reclassify = async () => {
    setBusy(true)
    try {
      const r = await api.reclassify()
      toast(r.changed > 0 ? `Re-sorted ${r.changed} of ${r.checked.toLocaleString()} transactions` : 'Every transaction is already in the right place', 'success')
      if (r.changed > 0) onChanged()
    } catch (err) {
      toast((err as Error).message, 'error')
    } finally {
      setBusy(false)
    }
  }

  const remove = (a: Account) =>
    open({
      kind: 'confirm',
      title: `Delete ${a.name}?`,
      body: `This removes the account and its ${a.transactions.toLocaleString()} imported transactions from Finance OS. Your statement files are not touched, so you can import them again.`,
      confirm: 'Delete account',
      onConfirm: async () => {
        try {
          await api.removeAccount(a.id)
          toast('Account deleted')
          onChanged()
          return true
        } catch (err) {
          toast((err as Error).message, 'error')
          return false
        }
      },
    })

  return (
    <>
      <Card title="Checks">
        <ul className="checks">
          {report.checks.map((c) => (
            <li key={c.title} className={`check-item check-item--${c.status}`}>
              <span className="check-icon" aria-hidden="true">
                <Icon name={c.status === 'ok' ? 'check' : 'alert'} size={15} stroke={2} />
              </span>
              <div>
                <strong>{hideIn(c.title)}</strong>
                <p>{hideIn(c.detail)}</p>
              </div>
              <span className="sr-only">{c.status === 'ok' ? 'Passed' : c.status === 'warn' ? 'Needs a look' : 'Failed'}</span>
            </li>
          ))}
        </ul>
      </Card>

      <div className="grid-2">
        <CashCard ccy="NGN" label="Naira cash" check={report.ngn} onSync={sync} />
        {report.usd.accounts > 0 && <CashCard ccy="USD" label="Dollar cash" check={report.usd} onSync={sync} />}
        <Card
          title="Sorting"
          action={
            <button type="button" className="btn btn--sm" onClick={reclassify} aria-busy={busy} disabled={busy}>
              Re-sort all
            </button>
          }
        >
          <p className="muted small prose">
            Finance OS sorts each line by its description and by the payees you have taught it. Re-sort after an update improves the rules. Anything you changed by hand stays as you left it.
          </p>
        </Card>
      </div>

      <Card
        title="Accounts"
        action={
          <div className="row-actions">
            <button type="button" className="btn btn--sm" onClick={onImport}>
              <Icon name="upload" size={14} /> Import
            </button>
            <button type="button" className="btn btn--sm" onClick={onAdd}>
              <Icon name="plus" size={14} stroke={2} /> Add account
            </button>
          </div>
        }
      >
        <ul className="rows">
          {report.accounts.map((h) => {
            const a = byId.get(h.id)
            return (
              <li key={h.id} className="row row--static acct-row">
                <div className="row-main">
                  <span className="row-title">
                    {h.name} {a?.mask && <span className="muted small num">•••• {last4(a.mask)}</span>}
                  </span>
                  <span className="row-sub">
                    {[h.institution, a ? KIND[a.kind] : null, h.coverageFrom && h.coverageTo ? `${monthYear(h.coverageFrom)} to ${monthYear(h.coverageTo)}` : 'no statements yet']
                      .filter(Boolean)
                      .join(' · ')}
                  </span>
                  {(h.missingMonths.length > 0 || h.chainBreaks.length > 0 || h.unverified > 0) && (
                    <div className="acct-issues">
                      {h.missingMonths.length > 0 && (
                        <span className="small">
                          <span className="tone-warn strong">Missing {h.missingMonths.length} month{h.missingMonths.length === 1 ? '' : 's'}:</span>{' '}
                          <span className="muted">
                            {h.missingMonths.slice(0, 8).map(monthYear).join(', ')}
                            {h.missingMonths.length > 8 ? ` and ${h.missingMonths.length - 8} more` : ''}
                          </span>
                        </span>
                      )}
                      {h.chainBreaks.length > 0 && (
                        <span className="small muted">
                          {h.chainBreaks.length} jump{h.chainBreaks.length === 1 ? '' : 's'} in the running balance, first on {fullDate(h.chainBreaks[0]!.on)}
                        </span>
                      )}
                      {h.unverified > 0 && <span className="small tone-loss">{h.unverified} statement{h.unverified === 1 ? '' : 's'} didn’t add up</span>}
                    </div>
                  )}
                </div>
                <div className="row-end">
                  <Money className="strong">{amount(h.balance, h.currency)}</Money>
                  <span className="muted small">{h.balanceAsOf ? `on ${fullDate(h.balanceAsOf)}` : 'no balance yet'}</span>
                </div>
                {a && (
                  <div className="row-actions">
                    <button type="button" className="icon-btn icon-btn--sm" onClick={() => onEdit(a)} aria-label={`Edit ${a.name}`} title="Edit">
                      <Icon name="pencil" size={15} />
                    </button>
                    <button type="button" className="icon-btn icon-btn--sm" onClick={() => remove(a)} aria-label={`Delete ${a.name}`} title="Delete">
                      <Icon name="trash" size={15} />
                    </button>
                  </div>
                )}
              </li>
            )
          })}
        </ul>
      </Card>

      {report.imports.length > 0 && (
        <Card title="Import history" className="card--flush">
          <div className="table-wrap">
            <table className="table">
              <thead>
                <tr>
                  <th scope="col">Period</th>
                  <th scope="col">Account</th>
                  <th scope="col" className="r">
                    Added
                  </th>
                  <th scope="col" className="r">
                    Already had
                  </th>
                  <th scope="col">Check</th>
                  <th scope="col" className="r">
                    Imported
                  </th>
                </tr>
              </thead>
              <tbody>
                {report.imports.map((i) => (
                  <tr key={i.id}>
                    <td className="nowrap">
                      {fullDate(i.from)} to {fullDate(i.to)}
                    </td>
                    <td>{i.accountName}</td>
                    <td className="r num">{i.added}</td>
                    <td className="r num muted">{i.skipped}</td>
                    <td>
                      {i.verified ? (
                        <span className="pill pill--gain">Adds up</span>
                      ) : (
                        <span className="pill pill--loss" title={i.issues}>
                          Check
                        </span>
                      )}
                    </td>
                    <td className="r nowrap muted small">{fullDate(i.at)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>
      )}
    </>
  )
}

function CashCard({ ccy, label, check, onSync }: { ccy: Currency; label: string; check: CashCheck; onSync: (ccy: Currency, c: CashCheck) => void }) {
  const matched = Math.abs(check.difference) < (ccy === 'NGN' ? 1 : 0.01)
  return (
    <Card title={label}>
      <dl className="compare">
        <div>
          <dt className="label">In Finance OS</dt>
          <dd>
            <Money className="stat-big">{amount(check.inFinanceOs, ccy)}</Money>
          </dd>
        </div>
        <div>
          <dt className="label">
            In {check.accounts} account{check.accounts === 1 ? '' : 's'}
          </dt>
          <dd>
            <Money className="stat-big">{amount(check.inAccounts, ccy)}</Money>
          </dd>
        </div>
      </dl>
      {matched ? (
        <p className="small tone-gain compare-foot">
          <Icon name="check" size={14} stroke={2.2} /> These match.
        </p>
      ) : (
        <div className="compare-foot">
          <span className="small muted">
            Out by <Money>{amount(check.difference, ccy)}</Money>
          </span>
          <button type="button" className="btn btn--sm btn--primary" onClick={() => onSync(ccy, check)} disabled={check.accounts === 0}>
            Use the accounts’ figure
          </button>
        </div>
      )}
    </Card>
  )
}
