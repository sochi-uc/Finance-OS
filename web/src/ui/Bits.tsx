import { useRef, type ReactNode } from 'react'
import { marketTone, ownPct, pct, tone } from '../lib/format'
import { isHidden } from '../lib/privacy'
import Icon from './Icon'
import { Count, useCount, useLens } from './motion'

/**
 * Your own amount. The formatters write dots while amounts are hidden; a screen reader hears "hidden".
 * It counts to a new value when it changes; `intro` makes a headline figure count on arrival too.
 */
export function Money({ children, className = '', intro, still }: { children: ReactNode; className?: string; intro?: boolean; still?: boolean }) {
  const ref = useRef<HTMLSpanElement>(null)
  useCount(ref, typeof children === 'string' ? children : null, { intro, still })
  if (!isHidden())
    return (
      <span ref={ref} className={`money num ${className}`}>
        {children}
      </span>
    )
  // Green or red would say which way it went.
  return (
    <span ref={ref} className={`money num ${className.replace(/\btone-\w+/g, '')}`}>
      <span className="money-dots" aria-hidden="true">{children}</span>
      <span className="sr-only">hidden</span>
    </span>
  )
}

/** Gain/loss pill: arrow + signed percentage, coloured by sign, never colour alone. `own` is a return on your money. */
export function Delta({ value, suffix, size = 'md', own = false }: { value: number; suffix?: ReactNode; size?: 'sm' | 'md'; own?: boolean }) {
  const t = own ? tone(value) : marketTone(value)
  return (
    <span className={`delta delta--${t} delta--${size}`}>
      {t !== 'flat' && <Icon name={t === 'gain' ? 'arrowUp' : 'arrowDown'} size={size === 'sm' ? 11 : 13} stroke={2.2} />}
      <span className="num">{own ? ownPct(value) : pct(value)}</span>
      {suffix}
    </span>
  )
}

export function Segmented<T extends string>({
  value,
  options,
  onChange,
  label,
}: {
  value: T
  options: { value: T; label: string }[]
  onChange: (v: T) => void
  label: string
}) {
  const index = Math.max(0, options.findIndex((o) => o.value === value))
  return (
    <div className="seg" role="radiogroup" aria-label={label} style={{ '--i': index, '--n': options.length } as React.CSSProperties}>
      <span className="seg-lens" aria-hidden="true" />
      {options.map((o) => (
        <button key={o.value} type="button" role="radio" aria-checked={o.value === value} className="seg-item" onClick={() => onChange(o.value)}>
          {o.label}
        </button>
      ))}
    </div>
  )
}

/** The sections of a page. Real links, so each one can be bookmarked, shared and opened in a new tab. */
export function Tabs<T extends string>({ value, options, href, label }: { value: T; options: { value: T; label: string }[]; href: (v: T) => string; label: string }) {
  const row = useLens<HTMLElement>(value)
  return (
    <nav ref={row} className="tabs" aria-label={label}>
      <span className="lens" aria-hidden="true" />
      {options.map((o) => (
        <a key={o.value} href={href(o.value)} className="tab-link" aria-current={o.value === value ? 'page' : undefined}>
          {o.label}
        </a>
      ))}
    </nav>
  )
}

/** A row of figures that belong together. Each is a way into the page that explains it. */
export function Figures({ children, label }: { children: ReactNode; label: string }) {
  return (
    <div className="figures" role="group" aria-label={label}>
      {children}
    </div>
  )
}

export function Figure({ label, value, sub, tone: t, onClick, plain }: { label: string; value: string; sub?: ReactNode; tone?: string; onClick?: () => void; plain?: boolean }) {
  const cls = `figure-value${t ? ` tone-${t}` : ''}`
  const body = (
    <>
      <span className="label">
        {label}
        {onClick && <Icon name="right" size={13} className="go-mark" />}
      </span>
      {plain ? <Count className={`${cls} num`}>{value}</Count> : <Money className={cls} intro>{value}</Money>}
      {sub && <span className="figure-sub">{sub}</span>}
    </>
  )
  return onClick ? (
    <button type="button" className="figure" onClick={onClick}>
      {body}
    </button>
  ) : (
    <div className="figure">{body}</div>
  )
}

export function Field({ label, hint, error, children }: { label: string; hint?: string; error?: string; children: ReactNode }) {
  return (
    <label className={`field${error ? ' has-error' : ''}`}>
      <span className="field-label">{label}</span>
      {children}
      {error ? (
        <span className="field-error" role="alert">
          {error}
        </span>
      ) : (
        hint && <span className="field-hint">{hint}</span>
      )}
    </label>
  )
}

export function Spinner({ label = 'Loading' }: { label?: string }) {
  return <span className="spinner" role="progressbar" aria-label={label} />
}

export function Empty({ icon, title, body, action }: { icon: string; title: string; body: string; action?: ReactNode }) {
  return (
    <div className="empty">
      <span className="empty-icon" aria-hidden="true">
        <Icon name={icon} size={24} />
      </span>
      <h3>{title}</h3>
      <p>{body}</p>
      {action}
    </div>
  )
}

export function Card({ title, action, children, className = '' }: { title?: ReactNode; action?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <section className={`card ${className}`}>
      {(title || action) && (
        <header className="card-head">
          {title && <h2 className="card-title">{title}</h2>}
          {action}
        </header>
      )}
      {children}
    </section>
  )
}
