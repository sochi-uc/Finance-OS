import { useRef, useState } from 'react'
import { api, ApiError } from '../../api/client'
import type { Account, AccountKind, Currency, ImportResult } from '../../api/types'
import { parseAmount, typed } from '../../lib/format'
import { last4 } from '../../lib/privacy'
import { useApp, useSubmit } from '../../state/actions'
import { Field, Money, Segmented } from '../../ui/Bits'
import Dialog, { FormDialog } from '../../ui/Dialog'
import Icon from '../../ui/Icon'
import { AmountInput, FileDrop, SecretInput } from '../../ui/inputs'
import Select from '../../ui/Select'
import { KIND, amount, fullDate } from './labels'

const MAX_BYTES = 10 * 1024 * 1024

/** Runs a request inside useSubmit: field errors land on inputs, anything else becomes a toast. */
async function attempt<T>(toast: (m: string, t?: 'error') => void, fn: () => Promise<T>): Promise<T | null> {
  try {
    return await fn()
  } catch (err) {
    if (err instanceof ApiError && err.problem?.errors) throw err
    toast((err as Error).message, 'error')
    return null
  }
}

export function AccountDialog({ account, onClose, onDone }: { account?: Account; onClose: () => void; onDone: () => void }) {
  const { toast } = useApp()
  const [name, setName] = useState(account?.name ?? '')
  const [institution, setInstitution] = useState(account?.institution ?? '')
  const [kind, setKind] = useState<AccountKind>(account?.kind ?? 'bank')
  const [currency, setCurrency] = useState<Currency>(account?.currency ?? 'NGN')
  const [number, setNumber] = useState<string | null>(null) // null until it's touched, so the saved one stays
  const [chn, setChn] = useState<string | null>(null)
  const [deposit, setDeposit] = useState<string | null>(null)
  const [depositBank, setDepositBank] = useState<string | null>(null)
  const [balance, setBalance] = useState(account && account.transactions === 0 && account.balance ? typed(account.balance) : '')
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  const saved = account?.hasNumber ? `Saved, ending ${last4(account.mask)}` : account?.mask ? `Ending ${last4(account.mask)}` : '0123456789'
  const fromStatements = !!account && account.transactions > 0
  const balanceOk = balance.trim() === '' || Number.isFinite(parseAmount(balance))

  return (
    <FormDialog
      open
      onClose={onClose}
      title={account ? `Edit ${account.name}` : 'Add account'}
      subtitle={account ? undefined : 'A bank account, wallet or card you want to follow.'}
      submitLabel={account ? 'Save' : 'Add account'}
      busy={busy}
      canSubmit={name.trim().length > 0 && institution.trim().length > 0 && balanceOk}
      initialFocus={first}
      onSubmit={() =>
        submit(async () => {
          const body = {
            name: name.trim(),
            institution: institution.trim(),
            kind,
            currency,
            mask: account?.mask || undefined,
            ...(number === null ? {} : { number: number.trim() }),
            ...(chn === null || kind !== 'broker' ? {} : { chn: chn.trim() }),
            ...(deposit === null || kind !== 'broker' ? {} : { depositNumber: deposit.trim() }),
            ...(depositBank === null || kind !== 'broker' ? {} : { depositBank: depositBank.trim() }),
            ...(fromStatements || balance.trim() === '' ? {} : { balance: parseAmount(balance), balanceAsOf: new Date().toISOString().slice(0, 10) }),
          }
          const saved = await attempt(toast, () => (account ? api.updateAccount(account.id, body) : api.addAccount(body)))
          if (!saved) return false
          toast(account ? 'Account saved' : `${saved.name} added`, 'success')
          onDone()
          onClose()
          return true
        })
      }
    >
      <div className="form-row">
        <Field label="Name" error={errors.name}>
          <input ref={first} className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder="Main account" maxLength={60} />
        </Field>
        <Field label="Bank or provider" error={errors.institution}>
          <input className="input" value={institution} onChange={(e) => setInstitution(e.target.value)} placeholder="UBA" maxLength={60} />
        </Field>
      </div>
      <Field label="Type" error={errors.kind}>
        <Select<AccountKind> label="Type" value={kind} onChange={setKind} options={(Object.keys(KIND) as AccountKind[]).map((k) => ({ value: k, label: KIND[k] }))} />
      </Field>
      <div className="form-row">
        <Field label="Currency" error={errors.currency}>
          <Segmented<Currency>
            label="Currency"
            value={currency}
            onChange={setCurrency}
            options={[
              { value: 'NGN', label: 'Naira' },
              { value: 'USD', label: 'Dollar' },
            ]}
          />
        </Field>
        <Field label={kind === 'broker' ? 'CSCS number' : 'Account number'} error={errors.number ?? errors.mask}>
          <input className="input num" inputMode="numeric" autoComplete="off" value={number ?? ''} onChange={(e) => setNumber(e.target.value.replace(/[^\d -]/g, ''))} placeholder={saved} maxLength={26} />
        </Field>
      </div>
 {kind === 'broker' && (
        <div className="form-row">
          <Field label="Pay-in account" hint="Where you send money to fund it." error={errors.depositNumber}>
            <input className="input num" inputMode="numeric" autoComplete="off" value={deposit ?? ''} onChange={(e) => setDeposit(e.target.value.replace(/[^\d -]/g, ''))} placeholder={account?.hasNumber ? 'Leave empty to keep it' : '0123456789'} maxLength={26} />
          </Field>
          <Field label="Its bank" error={errors.depositBank}>
            <input className="input" autoComplete="off" value={depositBank ?? ''} onChange={(e) => setDepositBank(e.target.value)} placeholder={account?.hasNumber ? 'Leave empty to keep it' : 'Paystack-Titan'} maxLength={60} />
          </Field>
        </div>
      )}
      {kind === 'broker' && (
        <Field label="CHN" hint="Your clearing house number, if you want it at hand." error={errors.chn}>
          <input className="input num" autoCapitalize="characters" autoComplete="off" spellCheck={false} value={chn ?? ''} onChange={(e) => setChn(e.target.value)} placeholder={account?.hasNumber ? 'Leave empty to keep it' : 'C000000000AB'} maxLength={26} />
        </Field>
      )}
      <p className="field-hint">
        Optional. Encrypted on your server, so you can copy it from the card. {kind === 'broker' ? '' : 'It also opens UBA and Access statements.'}
      </p>
      {fromStatements ? (
        <p className="field-hint">The balance comes from your latest statement ({amount(account.balance, account.currency)}{account.balanceAsOf ? ` on ${fullDate(account.balanceAsOf)}` : ''}).</p>
      ) : (
        <Field label="Current balance" hint="Optional. Importing a statement fills this in for you." error={errors.balance}>
          <AmountInput sign={currency === 'USD' ? '$' : '₦'} value={balance} onChange={setBalance} placeholder="0" />
        </Field>
      )}
    </FormDialog>
  )
}

/**
 * Statement upload. The password opens the file on the server once and is never stored or logged.
 * After import the dialog shows what happened, including whether the lines add up to the bank's totals.
 */
export function ImportDialog({ accounts, preselect, onClose, onDone }: { accounts: Account[]; preselect?: string; onClose: () => void; onDone: () => void }) {
  const { toast } = useApp()
  const [accountId, setAccountId] = useState(preselect ?? accounts[0]?.id ?? '')
  const [file, setFile] = useState<File | null>(null)
  const [password, setPassword] = useState('')
  const [result, setResult] = useState<ImportResult | null>(null)
  const { busy, errors, setErrors, submit } = useSubmit()
  const isPdf = !!file && /\.pdf$/i.test(file.name)
  const tooBig = !!file && file.size > MAX_BYTES

  if (result) {
    const ccy = accounts.find((a) => a.id === result.accountId)?.currency ?? 'NGN'
    return (
      <Dialog
        open
        onClose={onClose}
        title={result.verified ? 'Statement imported' : 'Imported, but it doesn’t add up'}
        subtitle={`${result.accountName} · ${fullDate(result.from)} to ${fullDate(result.to)}`}
        footer={
          <>
            <button
              type="button"
              className="btn btn--ghost"
              onClick={() => {
                setResult(null)
                setFile(null)
              }}
            >
              Import another
            </button>
            <button type="button" className="btn btn--primary" onClick={onClose}>
              Done
            </button>
          </>
        }
      >
        <div className="import-result">
          <p className={`import-verdict ${result.verified ? 'tone-gain' : 'tone-loss'}`}>
            <Icon name={result.verified ? 'check' : 'alert'} size={18} stroke={2} />
            {result.verified
              ? `All ${result.lines} lines match the bank’s printed totals.`
              : 'Some lines don’t match the bank’s totals. They were saved, so you can review them under Checks.'}
          </p>
          <dl className="summary">
            <div>
              <dt>New transactions</dt>
              <dd className="num strong">{result.added}</dd>
            </div>
            {result.confirmed > 0 && (
              <div>
                <dt>Alerts this statement confirmed</dt>
                <dd className="num">{result.confirmed}</dd>
              </div>
            )}
            {result.skipped > 0 && (
              <div>
                <dt>Already imported</dt>
                <dd className="num">{result.skipped}</dd>
              </div>
            )}
            <div>
              <dt>Money in</dt>
              <dd>
                <Money className="tone-gain">{amount(result.totalIn, ccy)}</Money>
              </dd>
            </div>
            <div>
              <dt>Money out</dt>
              <dd>
                <Money>{amount(result.totalOut, ccy)}</Money>
              </dd>
            </div>
            <div>
              <dt>Closing balance</dt>
              <dd>
                <Money className="strong">{amount(result.closing, ccy)}</Money>
              </dd>
            </div>
          </dl>
          {result.issues.length > 0 && (
            <ul className="import-issues small">
              {result.issues.slice(0, 6).map((i) => (
                <li key={i}>{i}</li>
              ))}
              {result.issues.length > 6 && <li className="muted">and {result.issues.length - 6} more</li>}
            </ul>
          )}
        </div>
      </Dialog>
    )
  }

  return (
    <FormDialog
      open
      onClose={onClose}
      title="Import statement"
      subtitle="A PDF from your bank, or a CSV export."
      submitLabel="Import"
      busy={busy}
      canSubmit={!!accountId && !!file && !tooBig}
      onSubmit={() =>
        submit(async () => {
          if (!file) return false
          const r = await attempt(toast, () => api.importStatement(accountId, file, password))
          if (!r) return false
          setPassword('')
          setResult(r)
          onDone()
          return true
        })
      }
    >
      {accounts.length > 1 && (
        <Field label="Account" error={errors.account}>
          <Select label="Account" value={accountId} onChange={setAccountId} options={accounts.map((a) => ({ value: a.id, label: a.name, hint: a.mask ? `•••• ${last4(a.mask)}` : a.institution }))} />
        </Field>
      )}
      <div className={`field${errors.file || tooBig ? ' has-error' : ''}`}>
        <span className="field-label">Statement file</span>
        <FileDrop
          file={file}
          accept=".pdf,.csv,application/pdf,text/csv"
          label="Drop the statement here, or tap to choose"
          note="PDF or CSV, up to 10 MB"
          onFile={(f) => {
            setFile(f)
            setErrors({})
          }}
        />
        {(errors.file || tooBig) && (
          <span className="field-error" role="alert">
            {errors.file ?? 'That file is over 10 MB.'}
          </span>
        )}
      </div>
      {(isPdf || errors.password) && (
        <Field label="PDF password" hint="Only if the file is locked. Used once to open it, never saved." error={errors.password}>
          <SecretInput autoComplete="off" value={password} onChange={setPassword} />
        </Field>
      )}
      <p className="field-hint">Importing the same statement twice is safe: lines already saved are skipped.</p>
    </FormDialog>
  )
}
