import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { api, ApiError } from '../api/client'
import type { User } from '../api/types'
import { Field } from '../ui/Bits'
import Icon, { BrandMark } from '../ui/Icon'
import { SecretInput } from '../ui/inputs'

function greeting() {
  const h = new Date().getHours()
  return h < 5 ? 'Good evening' : h < 12 ? 'Good morning' : h < 17 ? 'Good afternoon' : 'Good evening'
}

export default function AuthScreen({ onAuthenticated }: { onAuthenticated: (u: User) => void }) {
  const [mode, setMode] = useState<'login' | 'register'>('login')
  const [canRegister, setCanRegister] = useState(false)
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [name, setName] = useState('')
  const [error, setError] = useState<{ field?: string; text: string } | null>(null)
  const [busy, setBusy] = useState(false)
  const secret = useRef<HTMLInputElement>(null)
  const register = mode === 'register'

  // Sign-ups are a server setting: only offer them where they work.
  useEffect(() => {
    api.authOptions().then((o) => setCanRegister(o.registration), () => {})
  }, [])

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      onAuthenticated(register ? await api.register(email, password, name) : await api.login(email, password))
    } catch (err) {
      const field = err instanceof ApiError ? Object.keys(err.problem?.errors ?? {})[0] : undefined
      setError({ field, text: (err as Error).message })
      // Keep what was typed: one wrong letter shouldn't cost the whole password.
      secret.current?.focus()
      secret.current?.select()
    } finally {
      setBusy(false)
    }
  }

  const fieldError = (f: string) => (error?.field === f ? error.text : undefined)

  return (
    <div className="auth">
      <div className="wallpaper" aria-hidden="true" />
      <Scene />
      <main className="auth-side">
        <div className="auth-card glass">
          <BrandMark size={48} />
          <h1>{register ? 'Create your account' : greeting()}</h1>
          <p className="muted">{register ? 'Your accounts, shares and plans in one private place.' : 'Sign in to see where your money stands.'}</p>
          <form className="form" onSubmit={submit}>
            {register && (
              <Field label="Name" error={fieldError('displayName')}>
                <input className="input" autoComplete="name" required maxLength={60} value={name} onChange={(e) => setName(e.target.value)} />
              </Field>
            )}
            <Field label="Email" error={fieldError('email')}>
              <input className="input" type="email" autoComplete="username" autoFocus required maxLength={254} value={email} onChange={(e) => setEmail(e.target.value)} />
            </Field>
            <Field label="Password" hint={register ? 'At least 12 characters. A few random words work well.' : undefined} error={fieldError('password')}>
              <SecretInput
                ref={secret}
                autoComplete={register ? 'new-password' : 'current-password'}
                required
                minLength={register ? 12 : undefined}
                maxLength={128}
                value={password}
                onChange={setPassword}
              />
            </Field>
            {error && !error.field && (
              <p className="form-error auth-error" role="alert">
                <Icon name="alert" size={14} /> {error.text}
              </p>
            )}
            <button type="submit" className="btn btn--primary btn--lg btn--block" aria-busy={busy}>
              {register ? 'Create account' : 'Sign in'}
            </button>
          </form>
          {(canRegister || register) && (
            <p className="muted small">
              {register ? 'Already have an account?' : 'New here?'}{' '}
              <button
                type="button"
                className="link-btn"
                onClick={() => {
                  setMode(register ? 'login' : 'register')
                  setError(null)
                }}
              >
                {register ? 'Sign in' : 'Create an account'}
              </button>
            </p>
          )}
        </div>
      </main>
    </div>
  )
}

// ------------------------------------------------------------------ the scene

/**
 * Three cards drifting over a market line that draws itself, leaning towards the pointer. Pure decoration: the cards
 * carry no name, number or balance, because anyone can open this page. Everything moves by transform and opacity only,
 * and holds still under reduced motion.
 */
function Scene() {
  const el = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const scene = el.current
    if (!scene || !window.matchMedia('(hover: hover) and (prefers-reduced-motion: no-preference)').matches) return
    let frame = 0
    const on = (e: PointerEvent) => {
      cancelAnimationFrame(frame)
      frame = requestAnimationFrame(() => {
        scene.style.setProperty('--px', String(e.clientX / window.innerWidth - 0.5))
        scene.style.setProperty('--py', String(e.clientY / window.innerHeight - 0.5))
      })
    }
    window.addEventListener('pointermove', on, { passive: true })
    return () => {
      cancelAnimationFrame(frame)
      window.removeEventListener('pointermove', on)
    }
  }, [])

  return (
    <div className="scene" ref={el} aria-hidden="true">
      <svg className="scene-line" viewBox="0 0 800 400" preserveAspectRatio="none">
        <defs>
          <linearGradient id="scene-fill" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0" stopColor="var(--accent)" stopOpacity=".28" />
            <stop offset="1" stopColor="var(--accent)" stopOpacity="0" />
          </linearGradient>
          <linearGradient id="scene-stroke" x1="0" y1="0" x2="1" y2="0">
            <stop offset="0" stopColor="var(--accent)" />
            <stop offset="1" stopColor="var(--gold)" />
          </linearGradient>
        </defs>
        <path className="scene-area" d={`${LINE}V400H0Z`} fill="url(#scene-fill)" />
        <path className="scene-stroke" d={LINE} pathLength={1} fill="none" stroke="url(#scene-stroke)" strokeWidth="3" vectorEffect="non-scaling-stroke" />
      </svg>
      <div className="scene-stack">
        <SceneCard kind="shares" label="Shares">
          <path d="M24 148 62 128l30 12 40-44 34 18 44-52 36 20 46-46" fill="none" stroke="#fff" strokeWidth="3.5" strokeLinecap="round" strokeLinejoin="round" />
        </SceneCard>
        <SceneCard kind="dollars" label="Dollars">
          <text x="318" y="180" textAnchor="end" className="scene-sign">
            $
          </text>
        </SceneCard>
        <SceneCard kind="naira" label="Naira">
          <text x="318" y="180" textAnchor="end" className="scene-sign">
            ₦
          </text>
        </SceneCard>
      </div>
      <p className="scene-words">
        Every naira,
        <br />
        every share,
        <br />
        one place.
      </p>
    </div>
  )
}

const LINE = 'M0 330C60 318 90 340 140 300S220 262 270 280 350 320 400 250 480 190 530 214 610 236 660 150 740 96 800 60'

function SceneCard({ kind, label, children }: { kind: 'shares' | 'dollars' | 'naira'; label: string; children: ReactNode }) {
  return (
    <div className={`scene-slot scene-slot--${kind}`}>
      <svg className={`scene-card scene-card--${kind}`} viewBox="0 0 340 214">
        <text x="24" y="42" className="scene-label">
          {label}
        </text>
        {kind !== 'shares' && (
          <g transform="translate(24 76)">
            <rect width="42" height="32" rx="5" fill="#ecd08a" />
            <path d="M0 10.5h12.5M0 21.5h12.5M29.5 10.5H42M29.5 21.5H42M12.5 0v32M29.5 0v32" stroke="#7a5a1e" strokeOpacity=".7" fill="none" />
          </g>
        )}
        {children}
      </svg>
    </div>
  )
}
