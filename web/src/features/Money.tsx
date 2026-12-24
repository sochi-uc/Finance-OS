import { useEffect, useMemo, useState } from 'react'
import type { Account, Cashflow, TransactionFilter } from '../api/types'
import { ngn, usd } from '../lib/format'
import { useApp } from '../state/actions'
import type { MoneySection } from '../state/prefs'
import { useMoney, windowStart, type Range } from '../state/useMoney'
import { Card, Empty, Money as Amount, Segmented, Spinner } from '../ui/Bits'
import { AreaChart, FlowBars, Meter } from '../ui/charts'
import Icon from '../ui/Icon'
import Select from '../ui/Select'
import Budget from './Budget'
import Cash from './Cash'
import Accounts from './money/Accounts'
import { AccountDialog, ImportDialog } from './money/dialogs'
import { CADENCE, CATEGORY, amount, fullDate, monthYear, shortDate, signedAmount } from './money/labels'
import Reconcile from './money/Reconcile'
import Transactions from './money/Transactions'

type Open = { kind: 'import' } | { kind: 'account'; account?: Account } | null

/**
 * Money: one place for the cash you hold, the monthly plan and what your bank statements say happened.
 * Three headline figures sit above five sections; the section lives in the URL (#/money/budget).
 */
export default function Money({ section: tab, onSection: setTab }: { section: MoneySection; onSection: (s: MoneySection) => void }) {
  const [accountId, setAccountId] = useState<string>('all')
  const [range, setRange] = useState<Range>('12m')
  const [filter, setFilter] = useState<TransactionFilter>({})
  const [dialog, setDialog] = useState<Open>(null)
  const { accounts, cashflow, reconcile, error, stamp, reload } = useMoney(accountId, range)
  const { data, open } = useApp()

  // An account that was deleted elsewhere can't stay selected.
  useEffect(() => {
    if (accounts && accountId !== 'all' && !accounts.some((a) => a.id === accountId)) setAccountId('all')
  }, [accounts, accountId])

  const showTransactions = (f: TransactionFilter) => {
    setFilter(f)
    setTab('activity')
  }

  const ready = accounts && cashflow && reconcile ? { accounts, cashflow, reconcile } : null
  const scoped = accountId === 'all' ? (accounts ?? []) : (accounts ?? []).filter((a) => a.id === accountId)
  const lastOn = scoped.map((a) => a.lastOn).filter((d): d is string => !!d).sort().at(-1) ?? null
  const from = windowStart(lastOn, range)
  const hasData = !!accounts?.some((a) => a.transactions > 0)
  const isStatementTab = tab === 'spending' || tab === 'activity' || tab === 'reconcile'
  const statements = isStatementTab && !!ready && hasData
  const plan = data.budgetSummary
  const spent = ready?.cashflow.totals

  const accountOptions = [
    { value: 'all', label: 'All accounts', hint: (accounts?.length ?? 0) > 1 ? `${accounts!.length} accounts` : undefined },
    ...(accounts ?? []).map((a) => ({ value: a.id, label: a.name, hint: a.mask ? `•••• ${a.mask}` : a.institution })),
  ]

  const statementBody = () => {
    if (!ready) {
      return error ? (
        <Card>
          <Empty icon="alert" title="Couldn't load your accounts" body={error} action={<button type="button" className="btn btn--primary" onClick={() => void reload()}>Try again</button>} />
        </Card>
      ) : (
        <div className="pad">
          <Spinner label="Loading your accounts" />
        </div>
      )
    }
    if (!hasData) {
      const first = ready.accounts.length === 0
      return (
        <Card>
          <Empty
            icon="card"
            title={first ? 'See where your money goes' : 'Import your first statement'}
            body={
              first
                ? 'Add your bank account, then import a statement. Finance OS reads every line, checks it against the bank’s own totals and sorts your spending.'
                : 'Upload a statement PDF or CSV. Each line is checked against the bank’s printed totals before anything is saved.'
            }
            action={
              <button type="button" className="btn btn--primary" onClick={() => setDialog(first ? { kind: 'account' } : { kind: 'import' })}>
                <Icon name={first ? 'plus' : 'upload'} size={16} stroke={2} /> {first ? 'Add account' : 'Import statement'}
              </button>
            }
          />
        </Card>
      )
    }
    if (tab === 'activity') {
      return <Transactions accountId={accountId === 'all' ? undefined : accountId} from={from} filter={filter} onFilter={setFilter} stamp={stamp} currency={ready.cashflow.currency} onChanged={() => void reload()} />
    }
    if (tab === 'reconcile') {
      return (
        <Reconcile
          report={ready.reconcile}
          accounts={ready.accounts}
          onAdd={() => setDialog({ kind: 'account' })}
          onEdit={(account) => setDialog({ kind: 'account', account })}
          onImport={() => setDialog({ kind: 'import' })}
          onChanged={() => void reload()}
        />
      )
    }
    return <Overview flow={ready.cashflow} onShow={showTransactions} />
  }

  const action =
    tab === 'cash' ? (
      <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'balances' })}>
        <Icon name="pencil" size={15} /> Set balances
      </button>
    ) : tab === 'budget' ? (
      <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'budget' })}>
        <Icon name="plus" size={16} stroke={2} /> Add line
      </button>
    ) : statements ? (
      <button type="button" className="btn btn--primary" onClick={() => setDialog({ kind: 'import' })}>
        <Icon name="upload" size={16} stroke={2} /> Import statement
      </button>
    ) : null

  const span =
    statements && ready.cashflow.dataFrom && ready.cashflow.dataTo
      ? `${scoped.length === 1 ? scoped[0]!.name : `${scoped.length} accounts`} · statements from ${monthYear(ready.cashflow.dataFrom)} to ${monthYear(ready.cashflow.dataTo)}`
      : 'What you hold, what you planned and where it went'

  return (
    <div className="page">
      <Head sub={span} actions={action} />

      <div className="glance" role="group" aria-label="Money at a glance">
        <button type="button" className={`glance-item card${tab === 'cash' ? ' is-active' : ''}`} onClick={() => setTab('cash')}>
          <span className="label">Cash on hand</span>
          <Amount className="glance-value">{ngn(data.valuation.cashNgn)}</Amount>
          <span className="glance-sub muted">
            <Amount>{ngn(data.valuation.ngnCash)}</Amount> + <Amount>{usd(data.valuation.usdCash)}</Amount>
          </span>
        </button>
        <button type="button" className={`glance-item card${tab === 'budget' ? ' is-active' : ''}`} onClick={() => setTab('budget')}>
          <span className="label">{plan.unallocated < 0 ? 'Over plan' : 'Left to plan'}</span>
          <Amount className={`glance-value${plan.unallocated < 0 ? ' tone-loss' : ''}`}>{ngn(Math.abs(plan.unallocated))}</Amount>
          <span className="glance-sub muted">
            of <Amount>{ngn(plan.income)}</Amount> monthly income
          </span>
        </button>
        <button type="button" className={`glance-item card${isStatementTab ? ' is-active' : ''}`} onClick={() => setTab('spending')}>
          <span className="label">Monthly spending</span>
          {hasData && spent ? (
            <>
              <Amount className="glance-value">{amount(spent.avgMonthlySpending, ready!.cashflow.currency)}</Amount>
              <span className="glance-sub muted">average, {scoped.length === 1 ? scoped[0]!.name : 'all accounts'}</span>
            </>
          ) : (
            <>
              <span className="glance-value muted">No data yet</span>
              <span className="glance-sub muted">Import a statement</span>
            </>
          )}
        </button>
      </div>

      <div className="toolbar money-bar">
        <Segmented<MoneySection>
          label="Section"
          value={tab}
          onChange={setTab}
          options={[
            { value: 'cash', label: 'Accounts' },
            { value: 'budget', label: 'Budget' },
            { value: 'spending', label: 'Spending' },
            { value: 'activity', label: 'Activity' },
            { value: 'reconcile', label: reconcile?.checks.some((c) => c.status === 'fail') ? 'Checks •' : 'Checks' },
          ]}
        />
        {statements && (
          <div className="row-actions">
            {ready.accounts.length > 1 && <Select label="Account" value={accountId} onChange={setAccountId} options={accountOptions} className="money-account" />}
            {tab !== 'reconcile' && (
              <Segmented<Range>
                label="Period"
                value={range}
                onChange={setRange}
                options={[
                  { value: '3m', label: '3M' },
                  { value: '12m', label: '12M' },
                  { value: 'all', label: 'All' },
                ]}
              />
            )}
          </div>
        )}
      </div>

      {tab === 'cash' ? (
        <>
          {error && !accounts ? (
            statementBody()
          ) : accounts?.length === 0 ? (
            statementBody()
          ) : (
            <Accounts
              accounts={accounts}
              selected={accountId}
              onSelect={setAccountId}
              onAdd={() => setDialog({ kind: 'account' })}
              onEdit={(account) => setDialog({ kind: 'account', account })}
              onImport={() => setDialog({ kind: 'import' })}
              onActivity={() => showTransactions({})}
            />
          )}
          <h2 className="section-title">Cash in your portfolio</h2>
          <Cash />
        </>
      ) : tab === 'budget' ? <Budget /> : statementBody()}

      {dialog?.kind === 'import' && ready && (
        <ImportDialog accounts={ready.accounts} preselect={accountId === 'all' ? undefined : accountId} onClose={() => setDialog(null)} onDone={() => void reload()} />
      )}
      {dialog?.kind === 'account' && <AccountDialog account={dialog.account} onClose={() => setDialog(null)} onDone={() => void reload()} />}
    </div>
  )
}

function Head({ sub, actions }: { sub: React.ReactNode; actions?: React.ReactNode }) {
  return (
    <header className="page-head">
      <div>
        <h1 className="page-title">Money</h1>
        <p className="page-sub">{sub}</p>
      </div>
      {actions && <div className="page-actions">{actions}</div>}
    </header>
  )
}

// ------------------------------------------------------------------ overview

function Overview({ flow, onShow }: { flow: Cashflow; onShow: (f: TransactionFilter) => void }) {
  const ccy = flow.currency
  const t = flow.totals
  const f = (v: number) => amount(v, ccy)
  const spend = flow.categories.filter((c) => c.direction === 'out' && c.key !== 'self')
  const spendMax = Math.max(0, ...spend.map((c) => c.amount))
  const bars = useMemo(() => flow.months.map((m) => ({ label: monthYear(m.month).replace(/ (\d{2})(\d{2})$/, ' ’$2'), in: m.in, out: m.out, missing: !m.hasData })), [flow.months])
  // Points skip missing months, so each label carries its year: "3 Nov ’26" never reads as last month.
  const balance = useMemo(() => flow.balance.map((p) => ({ label: `${shortDate(p.on)} ’${p.on.slice(2, 4)}`, value: p.value })), [flow.balance])
  const missing = flow.months.filter((m) => !m.hasData).length

  return (
    <>
      <div className="kpis">
        <Stat label="Money in" value={f(t.in)} sub={`over ${t.months} month${t.months === 1 ? '' : 's'} of statements`} />
        <Stat label="Spending" value={f(t.spending)} sub={`about ${f(t.avgMonthlySpending)} a month`} />
        <Stat label="Sent to investments" value={f(t.invested)} sub={t.invested > 0 ? 'savings apps and brokers' : 'nothing yet'} />
        <Stat
          label="Kept"
          value={signedAmount(t.net, ccy)}
          tone={t.net < 0 ? 'loss' : undefined}
          sub={t.in > 0 ? `${t.savingsRatePct.toFixed(0)}% of what came in` : 'no money in yet'}
        />
      </div>

      {flow.insights.length > 0 && (
        <Card title="What stands out">
          <ul className="insights">
            {flow.insights.map((i) => (
              <li key={i.title} className={`insight insight--${i.tone}`}>
                <span className="insight-icon" aria-hidden="true">
                  <Icon name={i.tone === 'warn' ? 'alert' : i.tone === 'good' ? 'check' : 'sparkle'} size={16} stroke={1.9} />
                </span>
                <div>
                  <strong>{i.title}</strong>
                  <p>{i.body}</p>
                </div>
              </li>
            ))}
          </ul>
        </Card>
      )}

      <Card
        title="In and out by month"
        action={
          <ul className="legend legend--inline small">
            <li>
              <span className="swatch flow-in-swatch" /> In
            </li>
            <li>
              <span className="swatch flow-out-swatch" /> Out
            </li>
            {missing > 0 && (
              <li>
                <span className="swatch flow-missing-swatch" /> No statement
              </li>
            )}
          </ul>
        }
      >
        <FlowBars bars={bars} format={f} ariaLabel="Money in and out for each month" />
      </Card>

      <div className="grid-2">
        <Card title="Where it goes" action={<span className="muted small">{f(t.out)} out</span>}>
          <ul className="cat-list">
            {spend.map((c) => (
              <li key={c.key}>
                <button type="button" className="cat-row" onClick={() => onShow({ category: c.key, direction: 'out' })}>
                  <span className="cat-name">
                    {CATEGORY[c.key]}
                    <span className="muted small">{c.count}</span>
                  </span>
                  <Meter value={c.amount} max={spendMax} />
                  <span className="cat-amount">
                    <Amount>{f(c.amount)}</Amount>
                    {c.priorAvg > 0 && c.lastMonth >= 5_000 && c.lastMonth > c.priorAvg * 1.5 ? (
                      <span className="small tone-loss">up last month</span>
                    ) : (
                      <span className="muted small">{c.sharePct.toFixed(0)}%</span>
                    )}
                  </span>
                </button>
              </li>
            ))}
          </ul>
        </Card>

        <Card title="Balance" action={balance.length > 0 && <Amount className="muted small">{f(balance.at(-1)!.value)} now</Amount>}>
          {balance.length > 1 ? (
            <AreaChart points={balance} height={240} ariaLabel="Account balance over time" />
          ) : (
            <p className="muted pad">Import statements with a running balance to see this line.</p>
          )}
        </Card>
      </div>

      <div className="grid-2">
        <Card title="Who you pay most">
          <People list={flow.topPayees} format={f} tone="accent" onShow={(name) => onShow({ q: name, direction: 'out' })} />
        </Card>
        <Card title="Who pays you">
          {flow.topPayers.length === 0 ? (
            <p className="muted pad">No money in during this period.</p>
          ) : (
            <People list={flow.topPayers} format={f} tone="gain" onShow={(name) => onShow({ q: name, direction: 'in' })} />
          )}
        </Card>
      </div>

      <div className="grid-2">
        <Card title="Regular payments" action={<Icon name="repeat" size={16} className="muted" />}>
          {flow.recurring.length === 0 ? (
            <p className="muted pad">Nothing repeats yet. Payments show here after three similar ones on a steady rhythm.</p>
          ) : (
            <ul className="rows">
              {flow.recurring.map((r) => (
                <li key={r.counterparty + r.amount} className="row row--static">
                  <div className="row-main">
                    <span className="row-title">{r.counterparty}</span>
                    <span className="row-sub">
                      {CADENCE[r.cadence]} · {r.count} times · {r.active ? `next about ${shortDate(r.nextOn)}` : `last ${fullDate(r.lastOn)}`}
                    </span>
                  </div>
                  <div className="row-end">
                    <Amount className="strong">{f(r.amount)}</Amount>
                    {r.active ? <span className="pill pill--accent">Active</span> : <span className="muted small">stopped</span>}
                  </div>
                </li>
              ))}
            </ul>
          )}
        </Card>
        <Card title="Bank charges" action={<Amount className="muted small">{f(flow.fees.total)}</Amount>}>
          {flow.fees.count === 0 ? (
            <p className="muted pad">No charges in this period.</p>
          ) : (
            <ul className="rows">
              {flow.fees.breakdown.map((x) => (
                <li key={x.label} className="row row--static">
                  <div className="row-main">
                    <span className="row-title">{x.label}</span>
                    <span className="row-sub">
                      {x.count} deduction{x.count === 1 ? '' : 's'} · about {f(x.amount / Math.max(1, t.months))} a month
                    </span>
                  </div>
                  <Amount className="row-end strong">{f(x.amount)}</Amount>
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>

      <div className="grid-2 grid-2--weekdays">
        <Card title="When you spend" action={<span className="muted small">by day of the week</span>}>
          <Weekdays values={flow.weekdaySpend} format={f} />
        </Card>
        <Card title="Biggest payments">
          <ul className="rows">
            {flow.largest.map((x) => (
              <li key={x.id} className="row row--static">
                <div className="row-main">
                  <span className="row-title">{x.counterparty}</span>
                  <span className="row-sub">
                    {fullDate(x.postedOn)} · {CATEGORY[x.category]}
                  </span>
                </div>
                <Amount className="row-end strong">{f(-x.amount)}</Amount>
              </li>
            ))}
          </ul>
        </Card>
      </div>
    </>
  )
}

function Stat({ label, value, sub, tone }: { label: string; value: string; sub: string; tone?: 'loss' }) {
  return (
    <section className="card kpi kpi--static">
      <span className="label">{label}</span>
      <Amount className={`kpi-value${tone ? ` tone-${tone}` : ''}`}>{value}</Amount>
      <span className="kpi-sub muted">{sub}</span>
    </section>
  )
}

function People({ list, format, tone, onShow }: { list: Cashflow['topPayees']; format: (v: number) => string; tone: 'accent' | 'gain'; onShow: (name: string) => void }) {
  const max = Math.max(0, ...list.map((p) => p.amount))
  return (
    <ul className="cat-list">
      {list.map((p) => (
        <li key={p.name}>
          <button type="button" className="cat-row" onClick={() => onShow(p.name)} title={`Show payments involving ${p.name}`}>
            <span className="cat-name">
              <span className="clamp">{p.name}</span>
              <span className="muted small">{p.count}×</span>
            </span>
            <Meter value={p.amount} max={max} tone={tone} />
            <Amount className="cat-amount">{format(p.amount)}</Amount>
          </button>
        </li>
      ))}
    </ul>
  )
}

const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']

function Weekdays({ values, format }: { values: number[]; format: (v: number) => string }) {
  const max = Math.max(0, ...values)
  const top = values.indexOf(max)
  return (
    <ol className="weekdays" aria-label="Spending by day of the week">
      {DAYS.map((d, i) => (
        <li key={d} className={i === top && max > 0 ? 'is-top' : undefined} title={`${d}: ${format(values[i] ?? 0)}`}>
          <span className="weekday-bar">
            <span style={{ blockSize: `${max > 0 ? Math.max(4, ((values[i] ?? 0) / max) * 100) : 4}%` }} />
          </span>
          <span className="small muted">{d.slice(0, 1)}</span>
          <span className="sr-only">{format(values[i] ?? 0)}</span>
        </li>
      ))}
    </ol>
  )
}

