import { useEffect, useState } from 'react'
import { api } from '../../api/client'
import type { ApiKey, User } from '../../api/types'
import { ago } from '../../lib/format'
import { useApp, useSubmit } from '../../state/actions'
import { Card, Field, Segmented } from '../../ui/Bits'
import Icon from '../../ui/Icon'
import { SecretInput, Setting } from '../../ui/inputs'

export default function Security({ user, onUser, onSignOut }: { user: User; onUser: (u: User) => void; onSignOut: () => void }) {
  return (
    <>
      <Card title="You">
        <Name user={user} onUser={onUser} />
        <Setting title="Signed in on this device" note={user.email}>
          <button type="button" className="btn" onClick={onSignOut}>
            <Icon name="logout" size={15} /> Sign out
          </button>
        </Setting>
      </Card>
      <Password email={user.email} />
      <ApiKeys />
    </>
  )
}

function Name({ user, onUser }: { user: User; onUser: (u: User) => void }) {
  const { toast } = useApp()
  const [name, setName] = useState(user.displayName)
  const { busy, errors, submit } = useSubmit()
  const changed = name.trim() !== '' && name.trim() !== user.displayName
  return (
    <form
      onSubmit={(e) => {
        e.preventDefault()
        if (changed)
          void submit(async () => {
            onUser(await api.rename(name.trim()))
            toast('Name saved', 'success')
            return true
          })
      }}
    >
      <Field label="Your name" hint="Shown in the app and beside your changes in the activity list." error={errors.displayName}>
        <span className="inline-save">
          <input className="input" autoComplete="name" value={name} maxLength={60} onChange={(e) => setName(e.target.value)} />
          <button type="submit" className="btn btn--primary" aria-busy={busy} disabled={!changed}>
            Save
          </button>
        </span>
      </Field>
    </form>
  )
}

const MIN = 12

function Password({ email }: { email: string }) {
  const { toast } = useApp()
  const [open, setOpen] = useState(false)
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [failed, setFailed] = useState('')
  const { busy, errors, submit } = useSubmit()
  const close = () => {
    setOpen(false)
    setCurrent('')
    setNext('')
    setFailed('')
  }

  return (
    <Card title="Password">
      {!open ? (
        <Setting title="Change your password" note="Other devices are signed out within five minutes. This one stays in.">
          <button type="button" className="btn" onClick={() => setOpen(true)}>
            Change
          </button>
        </Setting>
      ) : (
        <form
          className="form form--narrow"
          onSubmit={(e) => {
            e.preventDefault()
            setFailed('')
            void submit(async () => {
              try {
                await api.changePassword(current, next)
              } catch (err) {
                if (!(err as { problem?: { errors?: unknown } }).problem?.errors) setFailed((err as Error).message)
                throw err
              }
              toast('Password changed', 'success')
              close()
              return true
            })
          }}
        >
          {/* Lets a password manager file the new one under the right account */}
          <input className="sr-only" type="email" autoComplete="username" value={email} readOnly tabIndex={-1} aria-hidden="true" />
          <Field label="Current password" error={errors.current}>
            <SecretInput autoFocus autoComplete="current-password" value={current} onChange={setCurrent} maxLength={128} />
          </Field>
          <Field label="New password" error={errors.next} hint={next.length === 0 ? `At least ${MIN} characters. A few random words work well.` : next.length < MIN ? `${MIN - next.length} more character${MIN - next.length === 1 ? '' : 's'}` : 'Long enough'}>
            <SecretInput autoComplete="new-password" value={next} onChange={setNext} maxLength={128} />
          </Field>
          <span className="strength" aria-hidden="true">
            <span style={{ transform: `scaleX(${Math.min(1, next.length / 20)})` }} className={next.length >= MIN ? 'is-ok' : ''} />
          </span>
          {failed && (
            <p className="form-error" role="alert">
              {failed}
            </p>
          )}
          <div className="row-actions">
            <button type="submit" className="btn btn--primary" aria-busy={busy} disabled={!current || next.length < MIN}>
              Change password
            </button>
            <button type="button" className="btn btn--ghost" onClick={close}>
              Cancel
            </button>
          </div>
        </form>
      )}
    </Card>
  )
}

function ApiKeys() {
  const { toast, open } = useApp()
  const [keys, setKeys] = useState<ApiKey[] | null>(null)
  const [name, setName] = useState('')
  const [readOnly, setReadOnly] = useState(true)
  const [secret, setSecret] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const load = () => api.keys().then(setKeys, (e: Error) => setError(e.message))
  useEffect(() => {
    void load()
  }, [])

  const create = async () => {
    setBusy(true)
    setError(null)
    try {
      const r = await api.createKey(name.trim(), readOnly)
      setSecret(r.secret)
      setName('')
      void load()
    } catch (e) {
      setError((e as Error).message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Card title="API keys">
      <p className="muted small pad-b">
        Let scripts and AI agents read or update your portfolio. Each key acts under its own name in your ledger, can be read-only, and is shown only once.
      </p>

      {secret && (
        <div className="secret" role="status">
          <div className="strong">Copy your key now. It won’t be shown again.</div>
          <div className="secret-row">
            <code className="secret-value">{secret}</code>
            <button
              type="button"
              className="btn btn--sm"
              onClick={async () => {
                await navigator.clipboard.writeText(secret)
                toast('Key copied')
              }}
            >
              <Icon name="copy" size={14} /> Copy
            </button>
          </div>
          <div className="muted small">
            Use it as <code>Authorization: Bearer &lt;key&gt;</code>.{' '}
            <button type="button" className="link-btn" onClick={() => setSecret(null)}>
              Done
            </button>
          </div>
        </div>
      )}

      <form
        className="key-form"
        onSubmit={(e) => {
          e.preventDefault()
          if (name.trim()) void create()
        }}
      >
        <Field label="New key name" error={error ?? undefined}>
          <input className="input" value={name} onChange={(e) => setName(e.target.value)} maxLength={40} placeholder="e.g. claude, price-bot" />
        </Field>
        <Segmented label="Access" value={readOnly ? 'read' : 'write'} onChange={(v) => setReadOnly(v === 'read')} options={[{ value: 'read', label: 'Read only' }, { value: 'write', label: 'Read & write' }]} />
        <button type="submit" className="btn btn--primary" aria-busy={busy} disabled={!name.trim()}>
          Create key
        </button>
      </form>

      <ul className="rows">
        {(keys ?? []).map((k) => (
          <li key={k.id} className="row row--static">
            <span className="key-icon" aria-hidden="true">
              <Icon name="key" size={16} />
            </span>
            <span className="row-main">
              <span className="row-title">
                {k.name} <span className={`pill${k.readOnly ? '' : ' pill--agent'}`}>{k.readOnly ? 'read' : 'read & write'}</span>
              </span>
              <span className="row-sub">
                <code>{k.prefix}</code> · created {ago(k.createdAt)} · {k.lastUsedAt ? `used ${ago(k.lastUsedAt)}` : 'never used'}
              </span>
            </span>
            <button
              type="button"
              className="btn btn--sm btn--danger-text"
              onClick={() =>
                open({
                  kind: 'confirm',
                  title: `Revoke “${k.name}”?`,
                  body: 'Anything using this key stops working immediately.',
                  confirm: 'Revoke',
                  onConfirm: async () => {
                    await api.revokeKey(k.id)
                    toast('Key revoked')
                    void load()
                  },
                })
              }
            >
              Revoke
            </button>
          </li>
        ))}
        {keys?.length === 0 && <li className="muted small pad">No keys yet.</li>}
      </ul>
    </Card>
  )
}

