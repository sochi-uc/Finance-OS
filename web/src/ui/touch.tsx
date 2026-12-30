import { useEffect, useLayoutEffect, useRef, useState, type PointerEvent, type RefObject } from 'react'
import Icon from './Icon'
import { calm } from './motion'

// What makes the app behave on a phone the way a phone app does: sheets that follow the finger and make room for
// the keyboard, pulling down to refresh, and pages that are where you left them. The look is in styles/touch.css.

/** The width at which dialogs become sheets and the tab bar appears; the same as in the stylesheets. */
const PHONE = '(max-width: 720px)'
const onPhone = () => window.matchMedia(PHONE).matches
/** A device without a mouse. Focusing a field there would throw the keyboard over a sheet that just opened. */
export const byTouch = () => window.matchMedia('(hover: none) and (pointer: coarse)').matches

// ------------------------------------------------------------------ sheets

/** Pull a sheet down by its head to close it. It follows the finger, and springs back when let go too early. */
export function useSwipeAway(sheet: RefObject<HTMLDialogElement | null>, onAway: () => boolean) {
  const drag = useRef<{ y: number; by: number; at: { y: number; t: number }[] } | null>(null)
  const settle = (to: string) => {
    const el = sheet.current
    if (!el) return
    el.style.transition = ''
    el.style.transform = to
  }
  // Without this the browser also reads a flick as page momentum, and spends the next tap on stopping it.
  useEffect(() => {
    const el = sheet.current
    const claim = (e: TouchEvent) => {
      if (drag.current && e.cancelable) e.preventDefault()
    }
    el?.addEventListener('touchmove', claim, { passive: false })
    return () => el?.removeEventListener('touchmove', claim)
  }, [sheet])
  return {
    onPointerDown(e: PointerEvent<HTMLElement>) {
      if (!onPhone() || !e.isPrimary || (e.target as Element).closest('button, a')) return
      drag.current = { y: e.clientY, by: 0, at: [{ y: e.clientY, t: e.timeStamp }] }
      e.currentTarget.setPointerCapture(e.pointerId)
    },
    onPointerMove(e: PointerEvent<HTMLElement>) {
      const d = drag.current
      const el = sheet.current
      if (!d || !el) return
      d.by = Math.max(0, e.clientY - d.y)
      d.at = [...d.at.filter((p) => e.timeStamp - p.t < 90), { y: e.clientY, t: e.timeStamp }]
      el.style.transition = 'none'
      el.style.transform = `translateY(${d.by}px)`
    },
    onPointerUp(e: PointerEvent<HTMLElement>) {
      const d = drag.current
      const el = sheet.current
      drag.current = null
      if (!d || !el || !d.by) return
      const first = d.at[0]!
      const speed = (e.clientY - first.y) / Math.max(16, e.timeStamp - first.t) // px per ms: a flick closes it too
      const away = d.by > el.offsetHeight * 0.3 || (speed > 0.5 && d.by > 24)
      settle(away && onAway() ? 'translateY(100%)' : '')
    },
    onPointerCancel() {
      drag.current = null
      settle('')
    },
  }
}

/** iPhones lay the keyboard over the page instead of shrinking it, so an open sheet sits on top of the keyboard itself. */
export function useAboveKeyboard(sheet: RefObject<HTMLElement | null>, open: boolean) {
  useEffect(() => {
    const vv = window.visualViewport
    if (!open || !vv) return
    const place = () => {
      const covered = onPhone() && vv.scale < 1.05 ? Math.max(0, Math.round(window.innerHeight - vv.height - vv.offsetTop)) : 0
      sheet.current?.style.setProperty('--keyboard', `${covered}px`)
    }
    place()
    vv.addEventListener('resize', place)
    vv.addEventListener('scroll', place)
    return () => {
      vv.removeEventListener('resize', place)
      vv.removeEventListener('scroll', place)
    }
  }, [sheet, open])
}

// ------------------------------------------------------------------ pull to refresh

const FAR = 60 // how far the marker comes down before letting go refreshes

/** Added to the Home Screen the app has no reload button, so pulling down at the top is how you ask for the latest. */
export function PullToRefresh({ onRefresh }: { onRefresh: () => Promise<unknown> }) {
  const ref = useRef<HTMLDivElement>(null)
  const refresh = useRef(onRefresh)
  refresh.current = onRefresh
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    const el = ref.current
    if (!el || busy) return
    let from: { x: number; y: number } | null = null
    let pull = 0
    const show = (by: number) => {
      pull = by
      el.style.setProperty('--pull', String(by / FAR))
      el.classList.toggle('is-ready', by >= FAR)
    }
    const start = (e: TouchEvent) => {
      const t = e.touches[0]
      from = null
      if (!t || e.touches.length > 1 || window.scrollY > 0 || document.querySelector('dialog[open]') || (e.target as Element).closest('.chart')) return
      from = { x: t.clientX, y: t.clientY }
    }
    const move = (e: TouchEvent) => {
      const t = e.touches[0]
      if (!from || !t) return
      if ('dragging' in document.documentElement.dataset) {
        from = null // the finger is carrying something
        show(0)
        return
      }
      const down = t.clientY - from.y
      if (window.scrollY > 0 || (!pull && Math.abs(t.clientX - from.x) > Math.abs(down))) {
        from = null
        show(0)
        return
      }
      el.classList.add('is-held')
      show(Math.min(FAR * 1.2, Math.max(0, down - 12) * 0.45)) // it gives less the further you pull
    }
    const end = () => {
      if (!from) return
      from = null
      el.classList.remove('is-held')
      if (pull < FAR) return show(0)
      setBusy(true)
      // Long enough to be seen, even when the answer is instant.
      void Promise.all([refresh.current(), new Promise((r) => setTimeout(r, 600))]).finally(() => {
        show(0)
        setBusy(false)
      })
    }
    window.addEventListener('touchstart', start, { passive: true })
    window.addEventListener('touchmove', move, { passive: true })
    window.addEventListener('touchend', end)
    window.addEventListener('touchcancel', end)
    return () => {
      window.removeEventListener('touchstart', start)
      window.removeEventListener('touchmove', move)
      window.removeEventListener('touchend', end)
      window.removeEventListener('touchcancel', end)
    }
  }, [busy])

  return (
    <div ref={ref} className={`pull${busy ? ' is-busy' : ''}`} role="status">
      <Icon name="repeat" size={18} />
      <span className="sr-only">{busy ? 'Refreshing' : ''}</span>
    </div>
  )
}

// ------------------------------------------------------------------ where you were

export const toTop = () => window.scrollTo({ top: 0, behavior: calm() ? 'auto' : 'smooth' })

const SETTLE = 1200 // how long a page may take to fill in after it opens

/** Scrolls to `y` and stays there while the page fills in above it, until it is done or the person scrolls. */
function hold(y: number) {
  const root = document.documentElement
  const go = () => window.scrollTo(0, y)
  go()
  if (!y) return
  root.style.setProperty('overflow-anchor', 'none') // or the browser would follow what moved instead
  const ro = new ResizeObserver(go)
  ro.observe(document.body)
  const done = () => {
    clearTimeout(t)
    ro.disconnect()
    root.style.removeProperty('overflow-anchor')
    for (const e of ['wheel', 'touchstart', 'keydown']) window.removeEventListener(e, done)
  }
  const t = setTimeout(done, SETTLE)
  for (const e of ['wheel', 'touchstart', 'keydown']) window.addEventListener(e, done, { passive: true })
  return done
}

/** Each page keeps its own scroll position. A new section of the same page starts at its tabs, not halfway down. */
export function useScrollMemory(page: string, route: string) {
  const spots = useRef(new Map<string, number>())
  const now = useRef({ page, route })
  useEffect(() => {
    history.scrollRestoration = 'manual' // the browser would restore the height of the page before
    const on = () => spots.current.set(now.current.route, window.scrollY)
    window.addEventListener('scroll', on, { passive: true })
    return () => window.removeEventListener('scroll', on)
  }, [])
  useLayoutEffect(() => {
    const was = now.current
    if (was.route === route) return
    now.current = { page, route }
    if (was.page !== page) return hold(spots.current.get(route) ?? 0)
    const tabs = document.querySelector<HTMLElement>('.page > .tabs, .page > .toolbar--tabs')
    if (!tabs) return
    const top = tabs.getBoundingClientRect().top + window.scrollY - (document.querySelector<HTMLElement>('.bar')?.offsetHeight ?? 0) - 8
    if (window.scrollY > top) window.scrollTo(0, top)
  }, [page, route])
}
