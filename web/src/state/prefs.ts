import { useCallback, useEffect, useRef, useState } from 'react'
import { crossfade } from '../ui/motion'
import { isHidden, setHidden as hideFigures } from '../lib/privacy'

export type Theme = 'system' | 'light' | 'dark'
const THEMES: Theme[] = ['system', 'light', 'dark']

function readPref<T extends string>(key: string, allowed: readonly T[], fallback: T): T {
  try {
    const v = localStorage.getItem(key) as T | null
    return v && allowed.includes(v) ? v : fallback // validate anything read from storage
  } catch {
    return fallback
  }
}

function writePref(key: string, value: string) {
  try {
    localStorage.setItem(key, value)
  } catch {
    /* storage disabled: preference just won't persist */
  }
}

export function useTheme() {
  const [theme, setTheme] = useState<Theme>(() => readPref('fos.theme', THEMES, 'dark'))
  useEffect(() => {
    const root = document.documentElement
    if (!root.dataset.theme) root.dataset.theme = theme
    else if (root.dataset.theme !== theme) crossfade(() => (root.dataset.theme = theme))
    writePref('fos.theme', theme)
    // The browser's own bars around the page take the page's colour.
    const paint = () => document.querySelector('meta[name="theme-color"]')?.setAttribute('content', getComputedStyle(document.body).backgroundColor)
    const system = window.matchMedia('(prefers-color-scheme: dark)')
    const t = setTimeout(paint) // after the crossfade has set the theme
    system.addEventListener('change', paint)
    return () => {
      clearTimeout(t)
      system.removeEventListener('change', paint)
    }
  }, [theme])
  return [theme, setTheme] as const
}

/** Hides every figure about your money, for opening the app in public. Remembered per device. */
export function usePrivacy() {
  const [hidden, setHidden] = useState(() => {
    hideFigures(readPref('fos.privacy', ['on', 'off'] as const, 'off') === 'on')
    return isHidden()
  })
  const toggle = useCallback(() => {
    hideFigures(!isHidden())
    setHidden(isHidden())
    writePref('fos.privacy', isHidden() ? 'on' : 'off')
  }, [])
  return [hidden, toggle] as const
}

export const VIEWS = ['overview', 'investments', 'money', 'research', 'journal', 'settings'] as const
export type View = (typeof VIEWS)[number]

export const MONEY_SECTIONS = ['cash', 'budget', 'spending', 'activity', 'reconcile'] as const
export type MoneySection = (typeof MONEY_SECTIONS)[number]

export const MARKET_SECTIONS = ['watchlist', 'news'] as const
export type MarketSection = (typeof MARKET_SECTIONS)[number]

export const JOURNAL_SECTIONS = ['notes', 'trades', 'changes'] as const
export type JournalSection = (typeof JOURNAL_SECTIONS)[number]

export const SETTINGS_SECTIONS = ['general', 'email', 'markets', 'security', 'data'] as const
export type SettingsSection = (typeof SETTINGS_SECTIONS)[number]

/** Jump to a page, optionally to a section inside it, and there to one account. */
export type Go = (v: View, section?: MoneySection | MarketSection | JournalSection | SettingsSection, account?: string) => void

const readHash = (): { view: View; section: MoneySection; market: MarketSection; journal: JournalSection; settings: SettingsSection; account?: string } => {
  const [head = '', tail = '', id = ''] = window.location.hash.replace(/^#\/?/, '').replace(/\?.*$/, '').split('/')
  // Cash and Budget used to be pages of their own; keep old links and bookmarks working.
  if (head === 'cash' || head === 'budget') return { view: 'money', section: head, market: 'watchlist', journal: 'notes', settings: 'general' }
  const view = VIEWS.includes(head as View) ? (head as View) : 'overview'
  const section = MONEY_SECTIONS.includes(tail as MoneySection) ? (tail as MoneySection) : 'cash'
  const market = MARKET_SECTIONS.includes(tail as MarketSection) ? (tail as MarketSection) : 'watchlist'
  const journal = JOURNAL_SECTIONS.includes(tail as JournalSection) ? (tail as JournalSection) : 'notes'
  const settings = SETTINGS_SECTIONS.includes(tail as SettingsSection) ? (tail as SettingsSection) : 'general'
  const account = view === 'money' && /^[0-9a-f-]{36}$/i.test(id) ? id : undefined
  return { view, section, market, journal, settings, account }
}

/** View lives in the URL hash: refresh, back/forward and deep links all work. */
export function useView() {
  const [route, setRoute] = useState(readHash)
  useEffect(() => {
    const on = () => setRoute(readHash())
    window.addEventListener('hashchange', on)
    return () => window.removeEventListener('hashchange', on)
  }, [])
  const go = useCallback<Go>((v, section, account) => {
    window.location.hash = `/${[v, section, account].filter(Boolean).join('/')}`
  }, [])
  return [route.view, go, route.section, route.market, route.settings, route.account, route.journal] as const
}

function isEditable(el: EventTarget | null) {
  const e = el as HTMLElement | null
  return !!e && (e.tagName === 'INPUT' || e.tagName === 'TEXTAREA' || e.tagName === 'SELECT' || e.isContentEditable)
}

/** Single-key shortcuts; ⌘/Ctrl+K is always allowed. Ignored while typing or when a dialog is open. */
export function useHotkeys(map: Record<string, (e: KeyboardEvent) => void>) {
  const ref = useRef(map)
  ref.current = map
  useEffect(() => {
    const on = (e: KeyboardEvent) => {
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        ref.current['mod+k']?.(e)
        return
      }
      if (e.defaultPrevented || e.metaKey || e.ctrlKey || e.altKey) return
      if (isEditable(e.target) || document.querySelector('dialog[open]')) return
      const h = ref.current[e.key.toLowerCase()]
      if (h) {
        e.preventDefault()
        h(e)
      }
    }
    window.addEventListener('keydown', on)
    return () => window.removeEventListener('keydown', on)
  }, [])
}
