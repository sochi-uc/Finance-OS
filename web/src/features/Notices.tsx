import { useEffect, useRef, useState, type PointerEvent } from 'react'
import { api } from '../api/client'
import type { Notice } from '../api/types'
import { ago, pct, price } from '../lib/format'
import { hideIn } from '../lib/privacy'
import { useApp } from '../state/actions'
import type { Go, JournalSection, MarketSection, MoneySection, SettingsSection, View } from '../state/prefs'
import Dialog from '../ui/Dialog'
import Icon from '../ui/Icon'
import { calm, useGlide } from '../ui/motion'
import { byTouch } from '../ui/touch'

const ICON: Record<string, string> = { attention: 'alert', payments: 'repeat', investing: 'investments', spending: 'budget', dividends: 'coins', ideas: 'news' }
export const noticeIcon = (group: string, n: Notice) => (n.tone === 'good' && group !== 'dividends' && group !== 'ideas' ? 'check' : (ICON[group] ?? 'bell'))

/** Follows a notice to the page it is about. */
export function follow(n: Notice, go: Go) {
  const [view, section] = (n.go ?? 'overview').split('/')
  go(view as View, section as MoneySection | MarketSection | JournalSection | SettingsSection | undefined)
}

/** Everything worth knowing today, most pressing first. Putting one away can be undone until the pane closes. */
export default function NoticesPane({ go, onClose }: { go: Go; onClose: () => void }) {
  const { notices } = useApp()
  // What was new when the pane opened stays marked while you read, though it counts as seen from now on.
  const [fresh, setFresh] = useState<Set<string>>(() => new Set())
  const [away, setAway] = useState<string[]>([])
  const awayRef = useRef(away)
  awayRef.current = away
  const list = useGlide<HTMLDivElement>()

  const groups = notices?.groups.map((g) => ({ ...g, items: g.items.filter((i) => !away.includes(i.key)) })).filter((g) => g.items.length > 0) ?? []
  const undoable = (notices?.groups ?? []).flatMap((g) => g.items).filter((i) => away.includes(i.key)).length
  const unseen = (notices?.groups ?? []).flatMap((g) => g.items).filter((i) => i.new).map((i) => i.key)
  const waiting = unseen.join(' ')
  useEffect(() => {
    if (!waiting) return
    const keys = waiting.split(' ')
    setFresh((f) => new Set([...f, ...keys]))
    void api.seenNotices(keys).catch(() => {})
  }, [waiting])

  // Kept until you close the pane or leave the app, so undo is instant and needs no question first.
  useEffect(() => {
    const keep = () => {
      if (awayRef.current.length) void api.dismissNotices(awayRef.current).catch(() => {})
    }
    const hidden = () => document.visibilityState === 'hidden' && keep()
    document.addEventListener('visibilitychange', hidden)
    return () => {
      document.removeEventListener('visibilitychange', hidden)
      keep()
    }
  }, [])

  const left = groups.reduce((n, g) => n + g.items.length, 0)
  const urgent = groups.flatMap((g) => g.items).filter((i) => i.priority === 1).length
  return (
    <Dialog
      open
      onClose={onClose}
      size="pane"
      title="Notifications"
      subtitle={!notices ? undefined : urgent ? `${urgent} ${urgent === 1 ? 'thing needs' : 'things need'} you now` : left ? 'Nothing urgent. You’re on top of it.' : undefined}
      footer={
        undoable > 0 && (
          <>
            <span className="muted small notice-away">{undoable} put away</span>
            <button type="button" className="btn btn--sm" onClick={() => setAway([])}>
              Undo
            </button>
          </>
        )
      }
    >
      {!notices ? (
        <ul className="notice-wait" aria-label="Loading">
          {[0, 1, 2].map((i) => (
            <li key={i}>
              <span className="ghost" />
            </li>
          ))}
        </ul>
      ) : left === 0 ? (
        <div className="notice-clear">
          <span className="notice-clear-mark" aria-hidden="true">
            <Icon name="check" size={30} stroke={2} />
          </span>
          <strong>All caught up</strong>
          <p className="muted">New dividends, payments and nudges will show up here by themselves.</p>
        </div>
      ) : (
        <div ref={list} className="notice-groups">
          {groups.map((g) => (
            <section key={g.key} aria-labelledby={`n-${g.key}`}>
              <h3 id={`n-${g.key}`} className="notice-group">
                {g.label}
              </h3>
              {g.hint && <p className="notice-hint">{g.hint}</p>}
              <Items>
                {g.items.map((n) => (
                  <Item
                    key={n.key}
                    n={n}
                    icon={noticeIcon(g.key, n)}
                    fresh={fresh.has(n.key)}
                    onAway={() => setAway((a) => [...a, n.key])}
                    onOpen={() => {
                      follow(n, go)
                      onClose()
                    }}
                  />
                ))}
              </Items>
            </section>
          ))}
        </div>
      )}
    </Dialog>
  )
}

function Items({ children }: { children: React.ReactNode }) {
  const ref = useGlide<HTMLUListElement>()
  return (
    <ul ref={ref} className="notices">
      {children}
    </ul>
  )
}

function Item({ n, icon, fresh, onAway, onOpen }: { n: Notice; icon: string; fresh: boolean; onAway: () => void; onOpen: () => void }) {
  const { card, handlers } = useSwipeOff(onAway)
  return (
    <li className="notice-slot">
      <span className="notice-behind" aria-hidden="true">
        Put away
      </span>
      <article ref={card} className={`notice notice--${n.tone}`} {...handlers}>
        <span className="notice-icon" aria-hidden="true">
          <Icon name={icon} size={18} stroke={1.8} />
        </span>
        <div className="notice-text">
          <button type="button" className="notice-open" onClick={onOpen}>
            {fresh && (
              <span className="notice-dot">
                <span className="sr-only">New: </span>
              </span>
            )}
            {hideIn(n.title)}
          </button>
          <p>{hideIn(n.body)}</p>
          {n.source && <p className="notice-source">Rule of thumb: {n.source}</p>}
          {n.stocks && (
            <ul className="notice-stocks">
              {n.stocks.map((s) => (
                <li key={s.ticker} className={`pill${s.held ? ' pill--accent' : ''}`} title={s.held ? `${s.name}: you own this` : s.name}>
                  {s.ticker}
                  {s.price != null && <span className="num">{price(s.price)}</span>}
                  {s.changePct != null && s.changePct !== 0 && <span className={`num tone-${s.changePct > 0 ? 'gain' : 'loss'}`}>{pct(s.changePct, 1)}</span>}
                </li>
              ))}
            </ul>
          )}
          {n.links && (
            <ul className="notice-links">
              {n.links.map((l) => (
                <li key={l.url}>
                  <a href={l.url} target="_blank" rel="noopener noreferrer">
                    <span className="strong">{l.source}</span> {l.title}
                    <span className="sr-only"> (opens in a new tab)</span>
                  </a>
                </li>
              ))}
            </ul>
          )}
          {n.on && n.links && <span className="notice-when">{ago(n.on)}</span>}
        </div>
        <button type="button" className="icon-btn icon-btn--sm notice-x" onClick={onAway} aria-label={`Put away: ${hideIn(n.title)}`}>
          <Icon name="close" size={14} />
        </button>
      </article>
    </li>
  )
}

/**
 * Swipe left to put a notice away. It stays under the finger, resists the other way, and leaves at the speed it was
 * thrown. Let go early and it comes back.
 */
function useSwipeOff(onAway: () => void) {
  const card = useRef<HTMLElement>(null)
  const d = useRef<{ x: number; y: number; from: number; by: number; on: boolean; at: { x: number; t: number }[] } | null>(null)
  const put = (x: number) => {
    if (card.current) card.current.style.transform = x ? `translateX(${x}px)` : ''
  }
  const end = (e: PointerEvent, cancelled: boolean) => {
    const s = d.current
    const el = card.current
    d.current = null
    if (!s?.on || !el) return
    el.removeAttribute('data-swiping')
    const first = s.at[0]!
    const speed = (e.clientX - first.x) / Math.max(16, e.timeStamp - first.t) // px per ms
    const w = el.offsetWidth
    // Where it would coast to, not where the finger left it: a short flick counts.
    const gone = !cancelled && s.by < -24 && s.by + speed * 180 < -w * 0.45
    if (calm()) {
      put(0)
      if (gone) onAway()
      return
    }
    put(0)
    const to = gone ? -w - 40 : 0
    const ms = gone ? Math.min(260, Math.max(120, (w + s.by) / Math.max(1.2, -speed))) : 360
    const a = el.animate({ transform: [`translateX(${s.by}px)`, `translateX(${to}px)`] }, { id: 'swipe', duration: ms, easing: gone ? 'ease-out' : 'cubic-bezier(0.32, 0.72, 0, 1)', fill: gone ? 'forwards' : 'none' })
    if (gone) a.onfinish = onAway
  }
  return {
    card,
    handlers: {
      onPointerDown(e: PointerEvent) {
        if (e.pointerType === 'mouse' || !e.isPrimary || !byTouch()) return
        // Caught on its way back: carry on from where it is.
        const el = card.current!
        const running = el.getAnimations().filter((a) => a.id === 'swipe')
        const from = running.length ? new DOMMatrix(getComputedStyle(el).transform).m41 : 0
        running.forEach((a) => a.cancel())
        put(from)
        d.current = { x: e.clientX, y: e.clientY, from, by: from, on: false, at: [{ x: e.clientX, t: e.timeStamp }] }
      },
      onPointerMove(e: PointerEvent) {
        const s = d.current
        const el = card.current
        if (!s || !el) return
        const dx = e.clientX - s.x
        if (!s.on) {
          if (Math.abs(dx) < 10 || Math.abs(dx) < Math.abs(e.clientY - s.y)) return
          s.on = true
          s.x = e.clientX // start from here, so the 10 px of making sure don't show as a jump
          el.setPointerCapture(e.pointerId)
          el.setAttribute('data-swiping', '')
          return
        }
        const raw = s.from + e.clientX - s.x
        s.by = raw > 0 ? (raw * 60) / (60 + raw) / 2 : raw
        s.at = [...s.at.filter((p) => e.timeStamp - p.t < 90), { x: e.clientX, t: e.timeStamp }]
        put(s.by)
      },
      onPointerUp: (e: PointerEvent) => end(e, false),
      onPointerCancel: (e: PointerEvent) => end(e, true),
      onClickCapture(e: React.MouseEvent) {
        // The finger lifting after a swipe isn't a tap.
        if (card.current?.getAnimations().some((a) => a.id === 'swipe')) {
          e.preventDefault()
          e.stopPropagation()
        }
      },
    },
  }
}
