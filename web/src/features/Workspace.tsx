import { useCallback, useEffect, useMemo, useRef, useState, type CSSProperties, type MouseEvent } from 'react'
import type { User } from '../api/types'
import { ActionsProvider, type AppActions, type DialogSpec } from '../state/actions'
import { JOURNAL_SECTIONS, MARKET_SECTIONS, MONEY_SECTIONS, SETTINGS_SECTIONS, useHotkeys, useView, type Theme, type View } from '../state/prefs'
import { useMarket } from '../state/useMarket'
import { useNotices } from '../state/useNotices'
import { BANKING_EVENT, usePortfolio, type LiveStatus } from '../state/usePortfolio'
import Icon, { BrandMark } from '../ui/Icon'
import { Linger, useLens } from '../ui/motion'
import { PullToRefresh, toTop, useScrollMemory } from '../ui/touch'
import { ToastRegion, useToasts } from '../ui/Toasts'
import { WaitingApp } from '../ui/Waiting'
import CommandPalette from './CommandPalette'
import { DialogHost } from './dialogs'
import Investments from './Investments'
import Journal from './Journal'
import MoneyView from './Money'
import Overview from './Overview'
import Markets from './Research'
import Settings from './Settings'

const NAV: { view: View; label: string; icon: string; key: string }[] = [
  { view: 'overview', label: 'Overview', icon: 'overview', key: '1' },
  { view: 'investments', label: 'Investments', icon: 'investments', key: '2' },
  { view: 'money', label: 'Money', icon: 'card', key: '3' },
  { view: 'research', label: 'Markets', icon: 'research', key: '4' },
  { view: 'journal', label: 'Journal', icon: 'journal', key: '5' },
]

export default function Workspace({ user, onUser, theme, onTheme, privacy, onPrivacy, onSignOut }: {
  user: User
  onUser: (u: User) => void
  theme: Theme
  onTheme: (t: Theme) => void
  privacy: boolean
  onPrivacy: () => void
  onSignOut: () => void
}) {
  const { toasts, push, dismiss } = useToasts()
  const onError = useCallback((m: string) => push(m, 'error'), [push])
  const { data, error, live, reload, run } = usePortfolio(onError)
  const market = useMarket(data?.version)
  const notices = useNotices(data?.version, push)
  const [view, go, section, marketSection, settingsSection, account, journalSection] = useView()
  const [dialog, setDialog] = useState<DialogSpec | null>(null)
  const side = useSide(view, view === 'money' ? MONEY_SECTIONS.indexOf(section) : view === 'research' ? MARKET_SECTIONS.indexOf(marketSection) : view === 'journal' ? JOURNAL_SECTIONS.indexOf(journalSection) : view === 'settings' ? SETTINGS_SECTIONS.indexOf(settingsSection) : 0)
  // `!!data`: until the portfolio is here there is no row of links to measure.
  const nav = useLens<HTMLElement>(`${view} ${!!data}`)
  const tabbar = useLens<HTMLElement>(`${view} ${!!data}`)
  const [palette, setPalette] = useState(false)

  const actions = useMemo<AppActions | null>(() => (data ? { data, market, notices, run, toast: push, open: setDialog } : null), [data, market, notices, run, push])

  useHotkeys({
    'mod+k': () => setPalette((p) => !p),
    h: onPrivacy,
    b: () => data && setDialog({ kind: 'trade', side: 'buy' }),
    n: () => data && setDialog({ kind: 'notices' }),
    ...Object.fromEntries(NAV.map((n) => [n.key, () => go(n.view)])),
  })

  // A tab leads back to the section you left it on. The one you are on goes to the top first, then to its first section.
  const visited = useRef(new Map<View, string>())
  const sub = view === 'money' ? section : view === 'research' ? marketSection : view === 'journal' ? journalSection : view === 'settings' ? settingsSection : undefined
  const route = [view, sub, account].filter(Boolean).join('/')
  visited.current.set(view, route)
  useScrollMemory(view, route)
  const onTab = (e: MouseEvent) => {
    if (window.scrollY <= 0) return
    e.preventDefault()
    toTop()
  }

  const refresh = async () => {
    const [ok] = await Promise.all([reload(), market.refresh().catch(() => false)])
    if (ok) window.dispatchEvent(new Event(BANKING_EVENT))
    else push('Couldn’t refresh. Check your connection.', 'error')
  }

  if (!actions) {
    if (!error) return <WaitingApp />
    return (
      <div className="splash">
        {error && (
          <div className="splash-card" role="alert">
            <Icon name="alert" size={22} />
            <p>{error}</p>
            <button type="button" className="btn btn--primary" onClick={() => reload()}>
              Try again
            </button>
          </div>
        )}
      </div>
    )
  }

  const current = NAV.find((n) => n.view === view)
  const unread = notices?.unread ?? 0

  return (
    <ActionsProvider value={actions}>
      <div className="shell">
        <a href="#main" className="skip-link">
          Skip to content
        </a>

        <header className="bar">
          <div className="bar-in">
            <a className="brand" href="#/overview" aria-label="Finance OS, overview">
              <BrandMark size={30} />
              <span className="brand-name" aria-hidden="true">
                Finance OS
              </span>
            </a>
            <span className="bar-page" aria-hidden="true">
              {current?.label ?? 'Settings'}
            </span>
            <nav ref={nav} className="nav" aria-label="Main">
              <span className="lens" aria-hidden="true" />
              {NAV.map((n) => (
                <a key={n.view} href={`#/${n.view}`} className="nav-link" aria-current={view === n.view ? 'page' : undefined} title={`${n.label} (${n.key})`}>
                  {n.label}
                </a>
              ))}
            </nav>
            <div className="bar-tools">
              <span className={`live live--${live}`} role="status" title={live === 'live' ? 'Live: changes on your other devices show up here' : live === 'connecting' ? 'Reconnecting…' : 'Offline'}>
                {/* A new version of the data is a new dot, and a new dot pings once. */}
                <span key={data?.version} className="live-dot" aria-hidden="true" />
                <span className="live-label">{live === 'live' ? 'Live' : live === 'connecting' ? 'Syncing' : 'Offline'}</span>
              </span>
              <button type="button" className="icon-btn" onClick={() => setPalette(true)} aria-label="Search or act (⌘K)" title="Search or act (⌘K)">
                <Icon name="search" size={19} />
              </button>
              <button
                type="button"
                className="icon-btn bell"
                onClick={() => setDialog({ kind: 'notices' })}
                aria-haspopup="dialog"
                aria-label={unread ? `Notifications, ${unread} new (N)` : 'Notifications (N)'}
                title="Notifications (N)"
              >
                {/* A higher count is a new bell, and a new bell rings once. */}
                <Icon key={unread} name="bell" size={20} className={unread ? 'bell-ring' : undefined} />
                {unread > 0 && (
                  <span key={`n${unread}`} className="bell-count num" aria-hidden="true">
                    {unread > 9 ? '9+' : unread}
                  </span>
                )}
              </button>
              <button type="button" className="icon-btn" onClick={onPrivacy} aria-pressed={privacy} aria-label="Hide amounts (H)" title={privacy ? 'Show amounts (H)' : 'Hide amounts (H)'}>
                <Icon key={String(privacy)} name={privacy ? 'eyeOff' : 'eye'} size={19} className="pop" />
              </button>
              <button type="button" className="btn btn--primary bar-trade" onClick={() => setDialog({ kind: 'add' })} aria-haspopup="dialog" title="Add a trade, statement or note">
                <Icon name="plus" size={16} stroke={2} /> <span>Add</span>
              </button>
              <a href="#/settings" className="avatar" aria-label={`Settings, signed in as ${user.displayName}`} aria-current={view === 'settings' ? 'page' : undefined}>
                {user.displayName.slice(0, 1).toUpperCase()}
              </a>
            </div>
          </div>
        </header>

        <Connection live={live} />
        <PullToRefresh onRefresh={refresh} />

        <main id="main" className="content" tabIndex={-1} style={{ '--side': side } as CSSProperties}>
          {view === 'overview' && <Overview go={go} name={user.displayName} />}
          {view === 'investments' && <Investments />}
          {view === 'money' && <MoneyView section={section} account={account} go={go} />}
          {view === 'research' && <Markets section={marketSection} />}
          {view === 'journal' && <Journal section={journalSection} />}
          {view === 'settings' && <Settings section={settingsSection} user={user} onUser={onUser} theme={theme} onTheme={onTheme} privacy={privacy} onPrivacy={onPrivacy} onSignOut={onSignOut} />}
        </main>

        <nav ref={tabbar} className="tabbar" aria-label="Main">
          <span className="lens" aria-hidden="true" />
          {NAV.map((n) => (
            <a key={n.view} href={`#/${view === n.view ? n.view : (visited.current.get(n.view) ?? n.view)}`} className="tab" aria-current={view === n.view ? 'page' : undefined} onClick={view === n.view ? onTab : undefined}>
              <Icon name={n.icon} size={23} stroke={view === n.view ? 2 : 1.6} />
              <span>{n.label}</span>
            </a>
          ))}
        </nav>

        <Linger item={dialog}>{(spec) => <DialogHost spec={spec} go={go} onClose={() => setDialog(null)} />}</Linger>
        <CommandPalette open={palette} onClose={() => setPalette(false)} go={go} act={setDialog} privacy={privacy} onPrivacy={onPrivacy} />
        <ToastRegion toasts={toasts} onDismiss={dismiss} />
      </div>
    </ActionsProvider>
  )
}

/** Which way the next section comes in: 1 from the right, -1 from the left, 0 for another page, which rises instead. */
function useSide(view: View, step: number) {
  const last = useRef({ view, step, side: 0 })
  const was = last.current
  if (was.view !== view || was.step !== step) last.current = { view, step, side: was.view !== view ? 0 : step > was.step ? 1 : -1 }
  return last.current.side
}

/** Says in words that the figures may be old. A blip of a second or two isn't worth mentioning. */
function Connection({ live }: { live: LiveStatus }) {
  const [down, setDown] = useState(false)
  useEffect(() => {
    if (live === 'live') return setDown(false)
    const t = setTimeout(() => setDown(true), 2500)
    return () => clearTimeout(t)
  }, [live])
  return (
    <div className={`connection${down ? ' is-down' : ''}`} role="status">
      {down && (
        <>
          <Icon name="alert" size={15} />
          {live === 'offline' ? 'Offline. These are the last figures that loaded.' : 'Reconnecting. Figures may be out of date.'}
        </>
      )}
    </div>
  )
}
