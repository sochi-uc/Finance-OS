import { useEffect, useRef, useState, type ReactNode } from 'react'
import { api, ApiError } from '../../api/client'
import type { Account, Mail, MailBank, MailView } from '../../api/types'
import { ago, dayTime, ngn } from '../../lib/format'
import { last4 } from '../../lib/privacy'
import { useApp } from '../../state/actions'
import { useAccounts } from '../../state/useMoney'
import { useMail } from '../../state/useMail'
import { CardArt } from '../../ui/BankCard'
import { Card, Empty, Field, Money, Spinner } from '../../ui/Bits'
import Icon from '../../ui/Icon'
import { CopyLine, FileDrop, SecretInput, Setting, Switch } from '../../ui/inputs'
import Select from '../../ui/Select'

const out = { target: '_blank', rel: 'noopener noreferrer' } as const

/** Connects Gmail and says what to read from it. Every change saves itself. */
export default function BankEmail() {
  const { toast } = useApp()
  const accounts = useAccounts()
  const { view, setView, error, load } = useMail()
  const [editing, setEditing] = useState(false)
  const [failed, setFailed] = useState(false)

  // Google sends the browser back with ?connected or ?problem. Say it once, then clean the address.
  useEffect(() => {
    const answer = window.location.hash.split('?')[1]
    if (!answer) return
    history.replaceState(null, '', '#/settings/email')
    if (answer === 'connected') toast('Gmail connected. Reading your bank emails now.', 'success')
    else setFailed(true)
  }, [toast])

  if (!view) {
    return (
      <Card>
        {error ? (
          <Empty icon="alert" title="Couldn’t load this" body={error} action={<button type="button" className="btn btn--primary" onClick={() => void load()}>Try again</button>} />
        ) : (
          <Spinner label="Loading bank email" />
        )}
      </Card>
    )
  }

  const { mail } = view
  const attempt = async (fn: () => Promise<MailView>, done?: string) => {
    try {
      setView(await fn())
      if (done) toast(done, 'success')
      return true
    } catch (err) {
      toast((err as Error).message, 'error')
      return false
    }
  }

  return (
    <>
      {failed && mail.status !== 'connected' && (
        <p className="level-note" role="alert">
          <Icon name="alert" size={16} />
          <span>{mail.problem || 'That sign-in didn’t finish. Try connecting again.'}</span>
        </p>
      )}

      {mail.status === 'off' || editing ? (
        <Setup view={view} onView={setView} onCancel={editing ? () => setEditing(false) : undefined} />
      ) : (
        <Status mail={mail} load={load} onEdit={() => setEditing(true)} attempt={attempt} />
      )}

      <Card title="What to read">
        <p className="muted small pad-b">Only these exact addresses are ever opened, and only when Google confirms the bank really sent the message. Nothing else in your inbox is read.</p>
        <ul className="mail-banks">
          {mail.banks.map((b) => (
            <Bank key={b.key} bank={b} accounts={accounts} attempt={attempt} />
          ))}
        </ul>
      </Card>

      <Card title="Cash">
        <Setting title="Keep cash in step with your accounts" note="When a bank email changes a balance, Naira cash becomes the total of your Naira accounts.">
          <Switch label="Keep cash in step with your accounts" on={mail.followCash} onChange={(on) => void attempt(() => api.mailOptions({ followCash: on }), on ? 'Cash will follow your accounts' : 'Cash stays as you set it')} />
        </Setting>
        <dl className="facts">
          <div>
            <dt>Naira cash in the app</dt>
            <dd>
              <Money>{ngn(mail.cashInApp)}</Money>
            </dd>
          </div>
          <div>
            <dt>Total in your Naira accounts</dt>
            <dd>
              <Money>{ngn(mail.cashInAccounts)}</Money>
            </dd>
          </div>
        </dl>
      </Card>

      {mail.recent.length > 0 && <Recent mail={mail} />}
    </>
  )
}

type Attempt = (fn: () => Promise<MailView>, done?: string) => Promise<boolean>

// ------------------------------------------------------------------ connected

function Status({ mail, load, onEdit, attempt }: { mail: Mail; load: () => Promise<void>; onEdit: () => void; attempt: Attempt }) {
  const { toast, open } = useApp()
  const [busy, setBusy] = useState(false)
  const p = mail.progress
  const lost = mail.status === 'reconnect'

  const connect = async () => {
    setBusy(true)
    try {
      window.location.assign((await api.mailConnect()).url)
    } catch (err) {
      toast((err as Error).message, 'error')
      setBusy(false)
    }
  }

  return (
    <Card title="Gmail">
      <Setting
        title={
          <span className="mail-state">
            <span className={`mail-dot${lost || mail.problem ? ' is-warn' : ''}`} aria-hidden="true" />
            {lost ? 'Google needs your permission again' : `Connected to ${mail.address}`}
          </span>
        }
        note={
          p ? (
            <span role="status">{p.total > 0 ? `Reading ${p.bank}: ${p.done} of ${p.total}` : 'Looking for new bank emails…'}</span>
          ) : mail.checkedAt ? (
            <span title={dayTime(mail.checkedAt)}>Read-only. Checked {ago(mail.checkedAt)}, and every five minutes.</span>
          ) : (
            'Read-only. The first check is about to start.'
          )
        }
      >
        {lost ? (
          <button type="button" className="btn btn--primary" aria-busy={busy} onClick={connect}>
            Connect again
          </button>
        ) : (
          <button
            type="button"
            className="btn"
            disabled={!!p}
            onClick={async () => {
              try {
                if (!(await api.mailCheck()).started) toast('Already checked in the last minute')
                await load()
              } catch (err) {
                toast((err as Error).message, 'error')
              }
            }}
          >
            <Icon name="repeat" size={16} className={p ? 'is-spinning' : undefined} /> {p ? 'Checking' : 'Check now'}
          </button>
        )}
      </Setting>
      {p && p.total > 0 && (
        <span className="meter" aria-hidden="true">
          <span style={{ width: `${(p.done / p.total) * 100}%` }} />
        </span>
      )}
      {mail.problem && (
        <p className="level-note">
          <Icon name="alert" size={16} />
          <span>{mail.problem}</span>
        </p>
      )}
      <div className="card-foot">
        <button type="button" className="link-btn" onClick={onEdit}>
          Change Google details
        </button>
        <button
          type="button"
          className="btn btn--ghost btn--danger-text"
          onClick={() =>
            open({
              kind: 'confirm',
              title: 'Disconnect Gmail?',
              body: 'The app gives up its permission and forgets your Google details. Transactions already added stay.',
              confirm: 'Disconnect',
              onConfirm: () => attempt(() => api.mailDisconnect(), 'Gmail disconnected'),
            })
          }
        >
          Disconnect
        </button>
      </div>
    </Card>
  )
}

// ------------------------------------------------------------------ first time

function Step({ n, title, children }: { n: number; title: string; children: ReactNode }) {
  return (
    <li>
      <span className="step-n" aria-hidden="true">
        {n}
      </span>
      <div>
        <h3>{title}</h3>
        {children}
      </div>
    </li>
  )
}

/** Google only lets an app read mail through a project, so you make your own: free, and nobody else is in the middle. */
function Setup({ view, onView, onCancel }: { view: MailView; onView: (v: MailView) => void; onCancel?: () => void }) {
  const { mail, callbackUrl } = view
  const [id, setId] = useState(mail.clientId)
  const [secret, setSecret] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [fileError, setFileError] = useState('')
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [busy, setBusy] = useState(false)
  const saved = mail.hasSecret && id.trim() === mail.clientId && !secret

  const read = async (f: File | null) => {
    setFile(f)
    setFileError('')
    if (!f) return
    try {
      if (f.size > 20_000) throw new Error()
      const json = JSON.parse(await f.text()) as { web?: { client_id?: string; client_secret?: string; redirect_uris?: string[] }; installed?: unknown }
      if (json.installed) return setFileError('That one is for a desktop app. In step 3, choose “Web application” as the type.')
      if (!json.web?.client_id || !json.web.client_secret) throw new Error()
      setId(json.web.client_id)
      setSecret(json.web.client_secret)
      setErrors({})
      if (!json.web.redirect_uris?.includes(callbackUrl)) setFileError('This client doesn’t have the address from step 3 yet. Add it in Google, or connecting will be refused.')
    } catch {
      setFileError('That isn’t the client file from Google. It’s called client_secret_….json.')
    }
  }

  const connect = async () => {
    setBusy(true)
    setErrors({})
    try {
      if (!saved) onView(await api.mailClient(id.trim(), secret.trim()))
      window.location.assign((await api.mailConnect()).url)
    } catch (err) {
      if (err instanceof ApiError && err.problem?.errors) setErrors(Object.fromEntries(Object.entries(err.problem.errors).map(([k, v]) => [k, v[0] ?? 'Check this'])))
      else setErrors({ form: (err as Error).message })
      setBusy(false)
    }
  }

  return (
    <Card title={onCancel ? 'Change Google details' : 'Connect Gmail'}>
      <p className="prose muted">
        Your bank alerts and statements file themselves once this is done. You set it up once. The app can only read mail, never send or delete it.
      </p>
      <ol className="steps">
        <Step n={1} title="Make the Google client">
          <p>
            Open{' '}
            <a href="https://console.cloud.google.com/auth/overview/personal" {...out}>
              Google’s setup for personal apps
            </a>{' '}
            and make a project with any name. Choose “Web application” and add this redirect URI:
          </p>
          <CopyLine text={callbackUrl} label="the redirect address" />
          <p>Accept the terms, press Continue, then “Download JSON” before you close the box. Google won’t show the secret again.</p>
        </Step>
        <Step n={2} title="Turn on Gmail">
          <p>
            Open the{' '}
            <a href="https://console.cloud.google.com/apis/library/gmail.googleapis.com" {...out}>
              Gmail API
            </a>
            , check that your project is the one at the top, and press Enable.
          </p>
        </Step>
        <Step n={3} title="Bring it here">
          <div className="form">
            <FileDrop file={file} accept=".json,application/json" label="Drop the file Google gives you" note="client_secret_….json fills in both boxes" onFile={(f) => void read(f)} />
            {fileError && (
              <span className="field-error" role="alert">
                {fileError}
              </span>
            )}
            <Field label="Client ID" error={errors.clientId}>
              <input className="input" value={id} onChange={(e) => setId(e.target.value)} placeholder="….apps.googleusercontent.com" autoComplete="off" spellCheck={false} maxLength={200} />
            </Field>
            <Field label="Client secret" error={errors.clientSecret} hint={mail.hasSecret ? 'One is saved. Leave this empty to keep it.' : 'Encrypted on your server and never shown again.'}>
              <SecretInput value={secret} onChange={setSecret} autoComplete="off" maxLength={100} placeholder={mail.hasSecret ? 'Saved' : ''} />
            </Field>
            {errors.form && (
              <p className="form-error" role="alert">
                <Icon name="alert" size={14} /> {errors.form}
              </p>
            )}
            <p className="field-hint">Google will warn that it hasn’t checked this app. It’s your own, so choose Advanced, then continue, and tick the box that lets it read email.</p>
            <div className="row-actions">
              <button type="button" className="btn btn--primary btn--lg" aria-busy={busy} disabled={!id.trim() || (!secret.trim() && !saved)} onClick={connect}>
                Connect Gmail
              </button>
              {onCancel && (
                <button type="button" className="btn btn--ghost" onClick={onCancel}>
                  Cancel
                </button>
              )}
            </div>
          </div>
        </Step>
      </ol>
      <details className="fallback">
        <summary>Google doesn’t offer the personal setup?</summary>
        <p>
          Make a project the usual way with the audience set to “External”, create a “Web application” client with the same redirect URI, then open{' '}
          <a href="https://console.cloud.google.com/auth/audience" {...out}>
            Audience
          </a>{' '}
          and press “Publish app”. Left in testing, Google ends the permission every 7 days.
        </p>
      </details>
    </Card>
  )
}

// ------------------------------------------------------------------ one bank

const INSTITUTION = { uba: 'UBA', access: 'Access Bank', opay: 'OPay', bamboo: 'Bamboo' } as const

function Bank({ bank: b, accounts, attempt }: { bank: MailBank; accounts: Account[] | null; attempt: Attempt }) {
  const [password, setPassword] = useState('')
  const [asking, setAsking] = useState(false)
  const [busy, setBusy] = useState(false)
  const field = useRef<HTMLInputElement>(null)
  const into = accounts?.find((a) => a.id === b.filesInto)
  const usable = (accounts ?? []).filter((a) => (a.kind === 'broker') === (b.key === 'bamboo'))
  const on = b.alerts || b.statements
  const save = (patch: Parameters<typeof api.mailBank>[1] | object, done?: string) => attempt(() => api.mailBank(b.key, { accountId: b.accountId, ...patch }), done)
  const needsPassword = b.statementFrom !== null && b.statements && (asking || (!b.hasPassword && !b.passwordFromNumber))

  return (
    <li className={`mail-bank${on ? '' : ' is-off'}`}>
      <span className="mail-bank-card">
        <CardArt account={{ institution: INSTITUTION[b.key], name: b.name, mask: into?.mask ?? '', kind: b.key === 'bamboo' ? 'broker' : 'bank' }} />
      </span>
      <div className="mail-bank-main">
        <div className="mail-bank-head">
          <h3>{b.name}</h3>
          <span className="muted small">{b.added > 0 ? `${b.added.toLocaleString()} email${b.added === 1 ? '' : 's'} filed` : 'Nothing filed yet'}</span>
        </div>

        <Setting title="Alerts" note={b.key === 'opay' ? 'OPay only emails about money you send.' : b.key === 'bamboo' ? 'Adds each deposit Bamboo confirms, after its fee.' : b.alertFrom}>
          <Switch label={`${b.name} alerts`} on={b.alerts} onChange={(alerts) => void save({ alerts })} />
        </Setting>
        {b.statementFrom && (
          <Setting title="Monthly statements" note={b.statementFrom}>
            <Switch label={`${b.name} monthly statements`} on={b.statements} onChange={(statements) => void save({ statements })} />
          </Setting>
        )}

        {on && (
          <div className="mail-bank-form">
            <Field label="File into" error={accounts && !b.filesInto ? `Choose an account, or add one for ${b.name} in Money.` : undefined}>
              <Select
                label={`Account for ${b.name} emails`}
                value={b.accountId ?? ''}
                onChange={(v) => void save({ accountId: v || null })}
                options={[
                  { value: '', label: into && !b.accountId ? `${into.name} (matched by name)` : 'Match by name' },
                  ...usable.map((a) => ({ value: a.id, label: a.name, hint: a.mask ? `•••• ${last4(a.mask)}` : a.institution })),
                ]}
              />
            </Field>

            {needsPassword ? (
              <form
                className="field"
                onSubmit={async (e) => {
                  e.preventDefault()
                  if (!password.trim()) return
                  setBusy(true)
                  if (await save({ password }, 'Password saved. Trying the statements now.')) {
                    setPassword('')
                    setAsking(false)
                  }
                  setBusy(false)
                }}
              >
                <label className="field-label" htmlFor={`pw-${b.key}`}>
                  Statement password
                </label>
                <span className="inline-save">
                  <SecretInput id={`pw-${b.key}`} ref={field} value={password} onChange={setPassword} autoComplete="off" maxLength={128} />
                  <button type="submit" className="btn btn--primary" aria-busy={busy} disabled={!password.trim()}>
                    Save
                  </button>
                </span>
                <span className="field-hint">{b.passwordHint} It’s encrypted on your server and never shown again.</span>
              </form>
            ) : (
              b.statementFrom &&
              b.statements && (
                <div className="field">
                  <span className="field-label">Statement password</span>
                  <span className="saved-line">
                    <Icon name="check" size={16} stroke={2.2} /> {b.hasPassword ? 'Saved' : 'Worked out from the account number'}
                    <button type="button" className="link-btn" onClick={() => setAsking(true)}>
                      {b.hasPassword ? 'Replace' : 'Type one instead'}
                    </button>
                    {b.hasPassword && (
                      <button type="button" className="link-btn" onClick={() => void save({ forgetPassword: true }, 'Password forgotten')}>
                        Forget
                      </button>
                    )}
                  </span>
                </div>
              )
            )}
          </div>
        )}

        {b.locked > 0 && (
          <p className="level-note">
            <Icon name="alert" size={16} />
            <span>
              {b.locked} statement{b.locked === 1 ? ' is' : 's are'} still locked. {b.hasPassword ? 'The saved password didn’t open them.' : b.passwordFromNumber ? 'The account number didn’t open them.' : 'Add the account number to the card, or the password here.'}
            </span>
          </p>
        )}
        {b.unread > 0 && <p className="muted small">{b.unread === 1 ? '1 email was' : `${b.unread} emails were`} left alone. The list below says why.</p>}
      </div>
    </li>
  )
}

// ------------------------------------------------------------------ log

const OUTCOME: Record<Mail['recent'][number]['outcome'], { text: string; tone: string }> = {
  imported: { text: 'Added', tone: 'gain' },
  known: { text: 'Already there', tone: '' },
  pending: { text: 'Next check', tone: '' },
  otheraccount: { text: 'Other account', tone: '' },
  noaccount: { text: 'No account', tone: 'warn' },
  locked: { text: 'Locked', tone: 'warn' },
  nottrusted: { text: 'Not trusted', tone: 'loss' },
  unreadable: { text: 'Not read', tone: 'warn' },
}

function Recent({ mail }: { mail: Mail }) {
  const [all, setAll] = useState(false)
  const list = all ? mail.recent : mail.recent.slice(0, 6)
  return (
    <Card title="Latest bank emails">
      <ul className="rows">
        {list.map((r, i) => (
          <li key={`${r.receivedAt}-${i}`} className="row row--static">
            <span className="row-main">
              <span className="row-title">
                {r.bank} {r.kind}
                {r.kind === 'statement' && r.outcome === 'imported' && `, ${r.added} transactions`}
              </span>
              <span className="row-sub mail-why">
                {ago(r.receivedAt)}
                {r.detail && ` · ${r.detail}`}
              </span>
            </span>
            <span className={`pill${OUTCOME[r.outcome].tone ? ` pill--${OUTCOME[r.outcome].tone}` : ''}`}>{OUTCOME[r.outcome].text}</span>
          </li>
        ))}
      </ul>
      {mail.recent.length > 6 && (
        <button type="button" className="btn btn--ghost btn--block" onClick={() => setAll((a) => !a)}>
          {all ? 'Show fewer' : `Show all ${mail.recent.length}`}
        </button>
      )}
    </Card>
  )
}
