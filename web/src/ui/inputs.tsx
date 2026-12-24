import { useEffect, useId, useLayoutEffect, useRef, useState, type InputHTMLAttributes, type ReactNode, type Ref } from 'react'
import { api } from '../api/client'
import type { Listed, Market } from '../api/types'
import { marketTone, pct, price, typeAmount } from '../lib/format'
import { useApp } from '../state/actions'
import Icon from './Icon'

type Native = Omit<InputHTMLAttributes<HTMLInputElement>, 'value' | 'onChange'>

/** On/off, applied the moment it's touched. `label` names it for screen readers. */
export function Switch({ on, onChange, label, disabled }: { on: boolean; onChange: (on: boolean) => void; label: string; disabled?: boolean }) {
  return <button type="button" role="switch" aria-checked={on} aria-label={label} disabled={disabled} className={`switch${on ? ' is-on' : ''}`} onClick={() => onChange(!on)} />
}

/** One line of a settings card: what it is on the left, the control on the right. */
export function Setting({ title, note, children }: { title: ReactNode; note?: ReactNode; children?: ReactNode }) {
  return (
    <div className="setting">
      <div className="setting-text">
        <div className="strong">{title}</div>
        {note && <div className="muted small">{note}</div>}
      </div>
      {children}
    </div>
  )
}

/**
 * An amount that puts in its own commas while you type. "20k" becomes 20,000 and "1.5m" becomes 1,500,000.
 * The caret stays beside the digit you were editing. The value is the text as shown; read it with parseAmount.
 */
export function AmountInput({ value, onChange, sign, big, ref, ...rest }: Native & {
  value: string
  onChange: (v: string) => void
  sign?: '₦' | '$' | '%'
  big?: boolean
  ref?: Ref<HTMLInputElement>
}) {
  const el = useRef<HTMLInputElement>(null)
  const keep = useRef<number | null>(null) // digits to the left of the caret
  const shown = typeAmount(value)

  useLayoutEffect(() => {
    const left = keep.current
    keep.current = null
    if (left === null || !el.current || document.activeElement !== el.current) return
    let at = 0
    for (let seen = 0; at < shown.length && seen < left; at++) if (shown[at] !== ',') seen++
    el.current.setSelectionRange(at, at)
  })

  return (
    <span className={`amount-input${sign ? ' has-sign' : ''}${sign === '%' ? ' is-after' : ''}`}>
      {sign && <span aria-hidden="true">{sign}</span>}
      <input
        {...rest}
        ref={(node) => {
          el.current = node
          if (typeof ref === 'function') ref(node)
          else if (ref) ref.current = node
        }}
        className={`input num${big ? ' input--xl' : ''}`}
        inputMode="decimal"
        enterKeyHint="done"
        autoComplete="off"
        value={shown}
        onKeyDown={(e) => {
          // Backspace just after a comma should take the digit, not the comma that would come straight back.
          const t = e.currentTarget
          if (e.key === 'Backspace' && t.selectionStart === t.selectionEnd && t.selectionStart && shown[t.selectionStart - 1] === ',') t.setSelectionRange(t.selectionStart - 1, t.selectionStart - 1)
        }}
        onChange={(e) => {
          const raw = e.target.value
          const next = typeAmount(raw)
          const at = e.target.selectionStart ?? raw.length
          keep.current = /[km]/i.test(raw) ? next.length : raw.slice(0, at).replace(/[^\d.]/g, '').length
          onChange(next)
        }}
      />
    </span>
  )
}

/** A password field with a reveal button and a Caps Lock warning. */
export function SecretInput({ value, onChange, ref, ...rest }: Native & { value: string; onChange: (v: string) => void; ref?: Ref<HTMLInputElement> }) {
  const [shown, setShown] = useState(false)
  const [caps, setCaps] = useState(false)
  return (
    <>
      <span className="secret-input">
        <input
          {...rest}
          ref={ref}
          className="input"
          type={shown ? 'text' : 'password'}
          spellCheck={false}
          autoCapitalize="none"
          value={value}
          onChange={(e) => onChange(e.target.value)}
          onKeyUp={(e) => setCaps(e.getModifierState('CapsLock'))}
          onBlur={() => setCaps(false)}
        />
        <button type="button" className="icon-btn" aria-pressed={shown} aria-label={shown ? 'Hide what I typed' : 'Show what I typed'} onClick={() => setShown((s) => !s)}>
          <Icon name={shown ? 'eyeOff' : 'eye'} size={18} />
        </button>
      </span>
      {caps && <span className="field-hint tone-warn">Caps Lock is on</span>}
    </>
  )
}

/** Drop a file or tap to choose one. */
export function FileDrop({ file, onFile, accept, label, note }: { file: File | null; onFile: (f: File | null) => void; accept: string; label: string; note: string }) {
  const [over, setOver] = useState(false)
  return (
    <label
      className={`drop${over ? ' is-over' : ''}${file ? ' has-file' : ''}`}
      onDragOver={(e) => {
        e.preventDefault()
        setOver(true)
      }}
      onDragLeave={() => setOver(false)}
      onDrop={(e) => {
        e.preventDefault()
        setOver(false)
        const f = e.dataTransfer.files[0]
        if (f) onFile(f)
      }}
    >
      <input
        className="sr-only"
        type="file"
        accept={accept}
        onChange={(e) => {
          onFile(e.target.files?.[0] ?? null)
          e.target.value = '' // choosing the same file again still counts
        }}
      />
      <span className="drop-icon" aria-hidden="true">
        <Icon name={file ? 'check' : 'upload'} size={20} />
      </span>
      <span className="drop-text">
        <span className="strong">{file ? file.name : label}</span>
        <span className="muted small">{file ? `${file.size < 1024 * 1024 ? `${Math.ceil(file.size / 1024)} KB` : `${(file.size / 1024 / 1024).toFixed(1)} MB`} · tap to change` : note}</span>
      </span>
    </label>
  )
}

/** Text to paste somewhere else, with one tap to copy it. */
export function CopyLine({ text, label }: { text: string; label: string }) {
  const { toast } = useApp()
  return (
    <span className="copy-line">
      <code>{text}</code>
      <button
        type="button"
        className="btn btn--sm"
        aria-label={`Copy ${label}`}
        onClick={() => navigator.clipboard.writeText(text).then(() => toast('Copied'), () => toast('Couldn’t copy. Select the text instead.', 'error'))}
      >
        <Icon name="copy" size={14} /> Copy
      </button>
    </span>
  )
}

// ------------------------------------------------------------------ ticker

let listed: Promise<Listed[]> | null = null
const loadListed = () => (listed ??= api.listed().catch(() => ((listed = null), [])))

export interface Pick {
  ticker: string
  name: string
  market: Market
  price: number
}

/**
 * A ticker box that knows what trades in Lagos and what you already follow. Choosing one hands back its name, market
 * and current price, so the form can fill the rest in. Anything else can still be typed.
 */
export function TickerInput({ value, onChange, onPick, readOnly, ref }: {
  value: string
  onChange: (v: string) => void
  onPick: (p: Pick) => void
  readOnly?: boolean
  ref?: Ref<HTMLInputElement>
}) {
  const { data } = useApp()
  const id = useId()
  const box = useRef<HTMLInputElement>(null)
  const list = useRef<HTMLDivElement>(null)
  const [all, setAll] = useState<Listed[]>([])
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(-1)

  const q = value.trim().toUpperCase()
  const mine = new Map<string, Pick>()
  for (const w of data.watchlist) mine.set(w.ticker, { ticker: w.ticker, name: w.name, market: 'NGX', price: w.price })
  for (const h of data.holdings) mine.set(h.ticker, { ticker: h.ticker, name: h.name, market: h.market, price: h.price })
  const live = new Map(all.map((l) => [l.ticker, l]))
  const options = [...mine.values(), ...all.filter((l) => !mine.has(l.ticker)).map((l): Pick => ({ ticker: l.ticker, name: '', market: 'NGX', price: l.price }))]
    .filter((o) => !q || o.ticker.includes(q) || o.name.toUpperCase().includes(q))
    .sort((a, b) => Number(b.ticker.startsWith(q)) - Number(a.ticker.startsWith(q)))
    .slice(0, 40)
  const showing = open && options.length > 0 && !(options.length === 1 && options[0]!.ticker === q)

  useLayoutEffect(() => {
    const el = list.current
    if (!el || !showing) return
    el.showPopover()
    const place = () => {
      const r = box.current!.getBoundingClientRect()
      const width = Math.min(Math.max(r.width, 280), window.innerWidth - 16)
      const below = window.innerHeight - r.bottom - 14
      const h = Math.min(el.scrollHeight, 280)
      el.style.maxHeight = `${Math.min(280, Math.max(below, r.top - 14))}px`
      el.style.width = `${width}px`
      el.style.left = `${Math.min(Math.max(8, r.left), window.innerWidth - width - 8)}px`
      el.style.top = `${below >= h || below >= r.top ? r.bottom + 6 : Math.max(8, r.top - 6 - h)}px`
    }
    place()
    window.addEventListener('resize', place)
    window.addEventListener('scroll', place, true)
    return () => {
      window.removeEventListener('resize', place)
      window.removeEventListener('scroll', place, true)
      if (el.isConnected && el.matches(':popover-open')) el.hidePopover()
    }
  }, [showing, options.length])

  useEffect(() => {
    if (showing && active >= 0) document.getElementById(`${id}-${active}`)?.scrollIntoView({ block: 'nearest' })
  }, [showing, active, id])

  const choose = (o: Pick) => {
    const now = live.get(o.ticker)
    onPick(o.market === 'NGX' && now ? { ...o, price: now.price } : o)
    setOpen(false)
    setActive(-1)
  }

  return (
    <>
      <input
        ref={(node) => {
          box.current = node
          if (typeof ref === 'function') ref(node)
          else if (ref) ref.current = node
        }}
        className="input input--caps"
        role="combobox"
        aria-expanded={showing}
        aria-controls={`${id}-list`}
        aria-autocomplete="list"
        aria-activedescendant={showing && active >= 0 ? `${id}-${active}` : undefined}
        value={value}
        readOnly={readOnly}
        maxLength={15}
        placeholder="Search, e.g. UCAP"
        autoComplete="off"
        autoCapitalize="characters"
        spellCheck={false}
        onFocus={() => void loadListed().then(setAll)}
        onClick={() => !readOnly && setOpen(true)}
        onBlur={() => setOpen(false)}
        onChange={(e) => {
          onChange(e.target.value)
          setOpen(true)
          setActive(-1)
        }}
        onKeyDown={(e) => {
          if (readOnly) return
          if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault()
            setOpen(true)
            setActive((a) => Math.max(0, Math.min(options.length - 1, a + (e.key === 'ArrowDown' ? 1 : -1))))
          } else if (e.key === 'Enter' && showing && options[active]) {
            e.preventDefault()
            choose(options[active])
          } else if (e.key === 'Escape' && showing) {
            e.preventDefault()
            e.stopPropagation()
            setOpen(false)
          }
        }}
      />
      <div ref={list} id={`${id}-list`} popover="manual" role="listbox" aria-label="Matching names" className="dd-list ticker-list">
        {options.map((o, i) => {
          const now = o.market === 'NGX' ? live.get(o.ticker) : undefined
          return (
            <div
              key={o.ticker}
              id={`${id}-${i}`}
              role="option"
              aria-selected={o.ticker === q}
              className={`dd-opt${i === active ? ' is-active' : ''}`}
              onPointerDown={(e) => e.preventDefault() /* keep focus in the box */}
              onPointerMove={() => i !== active && setActive(i)}
              onClick={() => choose(o)}
            >
              <span className="ticker-opt">
                <span className="strong">{o.ticker}</span>
                {o.name && <span className="muted small">{o.name}</span>}
              </span>
              {now && (
                <span className="ticker-opt ticker-opt--end num">
                  <span>{price(now.price)}</span>
                  <span className={`small tone-${marketTone(now.changePct)}`}>{pct(now.changePct, 1)}</span>
                </span>
              )}
            </div>
          )
        })}
      </div>
    </>
  )
}
