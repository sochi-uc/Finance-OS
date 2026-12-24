import { createContext, useContext, useEffect, useLayoutEffect, useRef, useState, type ReactNode, type RefObject } from 'react'

// The parts of the app's motion that CSS can't do alone. The look and timing live in styles/motion.css.
// Everything here stands still when the device asks for reduced motion.

export const calm = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches

// ------------------------------------------------------------------ drawn when seen

let watcher: IntersectionObserver | null = null

/** A `ref` that marks an element with `data-seen` the first time it scrolls into view, so charts draw where you can see them. */
export function seen(el: Element | null) {
  if (!el || el.hasAttribute('data-seen')) return
  watcher ??= new IntersectionObserver((entries) => {
    for (const e of entries) {
      if (!e.isIntersecting) continue
      e.target.setAttribute('data-seen', '')
      watcher!.unobserve(e.target)
    }
  })
  watcher.observe(el)
  return () => watcher?.unobserve(el)
}

// ------------------------------------------------------------------ figures that count

const FIGURE = /^(\D*)(\d[\d,]*(?:\.\d+)?)(\D*)$/

/**
 * Counts the one number in `text` to its new value. The text React wrote is always the final, exact one and is what
 * the count ends on. Hidden amounts have no digits, so there is nothing to count.
 * With `intro` it also counts on arrival, from the smallest number with as many digits, so the width never jumps.
 */
export function useCount(ref: RefObject<HTMLElement | null>, text: string | null, { intro = false, still = false } = {}) {
  const last = useRef<string | null>(null)
  useLayoutEffect(() => {
    const before = last.current
    last.current = text
    const node = ref.current?.firstChild
    if (text === null || !(node instanceof Text)) return
    if (node.nodeValue !== text) node.nodeValue = text
    if (still || before === text || calm() || (before === null && !intro)) return

    const to = FIGURE.exec(text)
    const was = before === null ? null : FIGURE.exec(before)
    // A new sign or currency is a different figure, and a form's totals must keep up with typing.
    if (!to || (before !== null && was?.[1] !== to[1]) || (before !== null && ref.current!.closest('dialog'))) return
    const [, lead = '', digits = '', tail = ''] = to
    const end = Number(digits.replaceAll(',', ''))
    const whole = digits.split('.')[0]!.replaceAll(',', '').length
    const start = was ? Number(was[2]!.replaceAll(',', '')) : whole > 1 ? 10 ** (whole - 1) : 0
    if (start === end) return

    const places = digits.split('.')[1]?.length ?? 0
    const f = new Intl.NumberFormat('en-US', { minimumFractionDigits: places, maximumFractionDigits: places })
    const ms = was ? 420 : 650
    const t0 = performance.now()
    let frame = 0
    const step = (now: number) => {
      const t = Math.min(1, Math.max(0, (now - t0) / ms))
      node.nodeValue = t === 1 ? text : lead + f.format(start + (end - start) * (1 - (1 - t) ** 4)) + tail
      if (t < 1) frame = requestAnimationFrame(step)
    }
    step(t0)
    return () => cancelAnimationFrame(frame)
  }, [ref, text, intro, still])
}

/** A figure that isn't an amount of yours (an index, a percentage) and counts to its value. */
export function Count({ children, className }: { children: string; className?: string }) {
  const ref = useRef<HTMLSpanElement>(null)
  useCount(ref, children, { intro: true })
  return (
    <span ref={ref} className={className}>
      {children}
    </span>
  )
}

// ------------------------------------------------------------------ rows that change places

const MOST = 80 // longer lists change in one go

/** For a list: when rows are sorted, filtered, added or removed, the ones that stay glide to their new place. */
export function useGlide<T extends HTMLElement>() {
  const ref = useRef<T>(null)
  const places = useRef<Map<Element, { x: number; y: number }> | null>(null)
  // No dependencies: any render may have moved a row, and a row that didn't move costs nothing.
  useLayoutEffect(() => {
    const box = ref.current
    const before = places.current
    if (!box) {
      places.current = null
      return
    }
    const rows = [...box.children] as HTMLElement[]
    // A list that isn't on screen (the table on a phone) has no places to remember.
    if (rows.length > MOST || !box.offsetParent) {
      places.current = null
      return
    }
    const now = new Map(rows.map((r) => [r as Element, { x: r.offsetLeft, y: r.offsetTop }]))
    places.current = now
    if (!before || calm()) return
    const ease = 'cubic-bezier(0.32, 0.72, 0, 1)'
    for (const r of rows) {
      const from = before.get(r)
      const to = now.get(r)!
      if (!from) {
        r.animate({ opacity: [0, 1] }, { duration: 220, easing: 'ease-out' })
      } else if (from.x !== to.x || from.y !== to.y) {
        // Caught mid-glide: carry on from where it is, not from where it was going.
        const running = r.getAnimations().filter((a) => a.id === 'glide')
        const m = running.length ? new DOMMatrix(getComputedStyle(r).transform) : null
        running.forEach((a) => a.cancel())
        const dx = from.x - to.x + (m?.m41 ?? 0)
        const dy = from.y - to.y + (m?.m42 ?? 0)
        r.animate({ transform: [`translate(${dx}px, ${dy}px)`, 'none'] }, { id: 'glide', duration: 300, easing: ease })
      }
    }
  })
  return ref
}

// ------------------------------------------------------------------ the marker behind the current link

/** Slides the `.lens` inside a row of links to the one with `aria-current`. Clipping it moves it without stretching its corners. */
export function useLens<T extends HTMLElement>(current: string) {
  const ref = useRef<T>(null)
  useLayoutEffect(() => {
    const box = ref.current
    const lens = box?.querySelector<HTMLElement>(':scope > .lens')
    if (!box || !lens) return
    const place = () => {
      const on = box.querySelector<HTMLElement>(':scope > [aria-current]')
      lens.classList.toggle('is-off', !on)
      if (on?.offsetWidth) lens.style.clipPath = `inset(0 ${box.clientWidth - on.offsetLeft - on.offsetWidth}px 0 ${on.offsetLeft}px round var(--lens-r, 0px))`
    }
    place()
    // The font arriving or the window changing moves the links.
    const ro = new ResizeObserver(place)
    ro.observe(box)
    for (const c of box.children) if (c !== lens) ro.observe(c)
    return () => ro.disconnect()
  }, [current])
  return ref
}

// ------------------------------------------------------------------ leaving

const Leaving = createContext(false)
/** True while the dialog around you is on its way out. */
export const useLeaving = () => useContext(Leaving)

const EXIT = 260 // longest closing transition in motion.css

/** Keeps showing the last `item` just long enough for it to close. Each new item starts from scratch. */
export function Linger<T>({ item, children }: { item: T | null; children: (item: T) => ReactNode }) {
  const [held, setHeld] = useState({ item, n: 0 })
  if (item !== null && item !== held.item) setHeld({ item, n: held.n + 1 })
  const leaving = item === null && held.item !== null
  useEffect(() => {
    if (!leaving) return
    const t = setTimeout(() => setHeld((h) => ({ item: null, n: h.n })), EXIT)
    return () => clearTimeout(t)
  }, [leaving])
  const shown = item ?? held.item
  if (shown === null) return null
  return (
    <Leaving key={held.n} value={leaving}>
      {children(shown)}
    </Leaving>
  )
}

// ------------------------------------------------------------------ whole-page fades

/** Applies a change to the whole page (the theme) as a crossfade, where the browser can. */
export function crossfade(change: () => void) {
  if (!document.startViewTransition || calm()) change()
  else document.startViewTransition(change)
}
