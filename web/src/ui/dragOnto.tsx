import { useEffect, useLayoutEffect, useRef, useState, type PointerEvent as ReactPointerEvent, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import Icon from './Icon'
import { calm } from './motion'

// Hold something in a list, and a pane of places to drop it comes up. While it is held it sits under the finger;
// let go anywhere else and it goes back to where it came from. With a mouse there is no need to wait.

const HOLD = 350 // ms a finger must rest before the item is picked up; a scroll starts sooner than this
const SLOP = 8 // px a resting finger may wander

export interface Drop {
  key: string
  icon: string
  label: string
  note: string
}

interface Held<T> {
  item: T
  row: HTMLElement
  x: number
  y: number
}

export function useDragOnto<T>({ dropsFor, onDrop, preview }: { dropsFor: (item: T) => Drop[]; onDrop: (key: string, item: T) => void; preview: (item: T) => ReactNode }) {
  const [held, setHeld] = useState<Held<T> | null>(null)
  const [over, setOver] = useState<string | null>(null)
  const ghost = useRef<HTMLDivElement>(null)
  const pane = useRef<HTMLDivElement>(null)
  const at = useRef({ x: 0, y: 0 })
  const now = useRef<{ held: Held<T> | null; over: string | null; onDrop: typeof onDrop }>({ held: null, over: null, onDrop })
  now.current.onDrop = onDrop
  const waiting = useRef<(() => void) | null>(null)
  const justDropped = useRef(false)

  const place = () => {
    const el = ghost.current
    if (!el) return
    // Above the finger, where it can be read, and never off the side of the screen.
    const half = el.offsetWidth / 2 + 8
    const x = Math.min(Math.max(at.current.x, half), window.innerWidth - half)
    el.style.transform = `translate(${x}px, ${at.current.y}px) translate(-50%, -190%)`
  }
  useLayoutEffect(place, [held])

  const pickUp = (h: Held<T>) => {
    now.current.held = h
    document.documentElement.dataset.dragging = ''
    window.getSelection()?.removeAllRanges()
    setHeld(h)
  }

  const letGo = (drop: boolean) => {
    const { held: h, over: target } = now.current
    now.current.held = null
    now.current.over = null
    delete document.documentElement.dataset.dragging
    if (!h) return
    justDropped.current = true
    setTimeout(() => (justDropped.current = false), 50) // the click the browser sends after a mouse drag
    const finish = () => {
      setHeld(null)
      setOver(null)
    }
    if (drop && target) {
      finish()
      now.current.onDrop(target, h.item)
      return
    }
    const el = ghost.current
    if (!el || calm()) return finish()
    const home = h.row.getBoundingClientRect()
    const back = el.animate([{ transform: el.style.transform }, { transform: `translate(${home.left + home.width / 2}px, ${home.bottom}px) translate(-50%, -100%)`, opacity: 0 }], {
      duration: 240,
      easing: 'cubic-bezier(0.32, 0.72, 0, 1)',
      fill: 'forwards',
    })
    back.onfinish = finish
    back.oncancel = finish
  }

  // A finger that is carrying something must not also scroll the page. Safari only listens if this was here first.
  useEffect(() => {
    const still = (e: TouchEvent) => {
      if (now.current.held && e.cancelable) e.preventDefault()
    }
    window.addEventListener('touchmove', still, { passive: false })
    return () => {
      window.removeEventListener('touchmove', still)
      waiting.current?.()
      delete document.documentElement.dataset.dragging
    }
  }, [])

  const start = (e: ReactPointerEvent<HTMLElement>, item: T) => {
    if (!e.isPrimary || e.button !== 0 || now.current.held || (e.target as Element).closest('[data-no-drag]')) return
    waiting.current?.()
    const from = { x: e.clientX, y: e.clientY }
    const row = e.currentTarget
    const mouse = e.pointerType === 'mouse'
    const id = e.pointerId
    at.current = from

    const begin = () => pickUp({ item, row, ...at.current })
    const timer = setTimeout(begin, HOLD)
    const move = (ev: PointerEvent) => {
      if (ev.pointerId !== id) return
      at.current = { x: ev.clientX, y: ev.clientY }
      if (!now.current.held) {
        if (Math.hypot(ev.clientX - from.x, ev.clientY - from.y) <= SLOP) return
        if (!mouse) return stop() // it's a scroll
        clearTimeout(timer)
        begin()
        return
      }
      place()
      const hit = [...(pane.current?.querySelectorAll<HTMLElement>('[data-drop]') ?? [])].find((el) => {
        const r = el.getBoundingClientRect()
        return ev.clientX >= r.left && ev.clientX <= r.right && ev.clientY >= r.top && ev.clientY <= r.bottom
      })
      const key = hit?.dataset.drop ?? null
      if (key !== now.current.over) {
        now.current.over = key
        setOver(key)
      }
    }
    const up = (ev: PointerEvent) => {
      if (ev.pointerId !== id) return
      stop()
      letGo(true)
    }
    const cancel = () => {
      stop()
      letGo(false)
    }
    const esc = (ev: KeyboardEvent) => ev.key === 'Escape' && cancel()
    const menu = (ev: Event) => ev.preventDefault() // holding also asks for a context menu on some phones
    const stop = () => {
      clearTimeout(timer)
      waiting.current = null
      window.removeEventListener('pointermove', move)
      window.removeEventListener('pointerup', up)
      window.removeEventListener('pointercancel', cancel)
      window.removeEventListener('keydown', esc)
      window.removeEventListener('contextmenu', menu)
    }
    waiting.current = stop
    window.addEventListener('pointermove', move)
    window.addEventListener('pointerup', up)
    window.addEventListener('pointercancel', cancel)
    window.addEventListener('keydown', esc)
    if (!mouse) window.addEventListener('contextmenu', menu)
  }

  const layer =
    held &&
    createPortal(
      <>
        <div className="drop-pane" ref={pane}>
          <p className="drop-hint">Drop it on one of these</p>
          <div className="drop-list">
            {dropsFor(held.item).map((d) => (
              <div key={d.key} data-drop={d.key} className={`drop-spot${over === d.key ? ' is-over' : ''}`}>
                <Icon name={d.icon} size={20} />
                <span className="strong">{d.label}</span>
                <span className="small">{d.note}</span>
              </div>
            ))}
          </div>
        </div>
        <div className={`drag-ghost${over ? ' is-over' : ''}`} ref={ghost} aria-hidden="true">
          {preview(held.item)}
        </div>
      </>,
      document.body,
    )

  return { start, layer, heldItem: held?.item ?? null, wasDragged: () => justDropped.current }
}
