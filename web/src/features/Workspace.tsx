import { useCallback, useMemo, useState } from 'react'
import type { User } from '../api/types'
import { ActionsProvider, type AppActions, type DialogSpec } from '../state/actions'
import { useHotkeys, useView, type Theme, type View } from '../state/prefs'
import { useMarket } from '../state/useMarket'
import { usePortfolio } from '../state/usePortfolio'
import { Spinner } from '../ui/Bits'
import Icon, { BrandMark } from '../ui/Icon'
import { ToastRegion, useToasts } from '../ui/Toasts'
import CommandPalette from './CommandPalette'
import { DialogHost } from './dialogs'
import Investments from './Investments'
import Journal from './Journal'
import MoneyView from './Money'
import Overview from './Overview'
import Markets from './Research'
import Settings from './Settings'

const NAV: { view: View; label: string; short?: string; icon: string; key: string }[] = [
  { view: 'overview', label: 'Overview', short: 'Home', icon: 'overview', key: '1' },
  { view: 'investments', label: 'Investments', short: 'Invest', icon: 'investments', key: '2' },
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
  const [view, go, section, marketSection, settingsSection, account] = useView()
  const [dialog, setDialog] = useState<DialogSpec | null>(null)
  const [palette, setPalette] = useState(false)

  const actions = useMemo<AppActions | null>(() => (data ? { data, market, run, toast: push, open: setDialog } : null), [data, market, run, push])

  useHotkeys({
    'mod+k': () => setPalette((p) => !p),
    h: onPrivacy,
    b: () => data && setDialog({ kind: 'trade', side: 'buy' }),
    ...Object.fromEntries(NAV.map((n) => [n.key, () => go(n.view)])),
  })

  if (!actions) {
    return (
      <div className="splash">
        {error ? (
          <div className="splash-card" role="alert">
            <Icon name="alert" size={22} />
            <p>{error}</p>
            <button type="button" className="btn btn--primary" onClick={() => reload()}>
              Try again
            </button>
          </div>
        ) : (
          <Spinner label="Loading your portfolio" />
        )}
      </div>
    )
  }

  const current = NAV.find((n) => n.view === view)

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
            <nav className="nav" aria-label="Main">
              {NAV.map((n) => (
                <a key={n.view} href={`#/${n.view}`} className="nav-link" aria-current={view === n.view ? 'page' : undefined} title={`${n.label} (${n.key})`}>
                  {n.label}
                </a>
              ))}
            </nav>
            <div className="bar-tools">
              <span className={`live live--${live}`} role="status" title={live === 'live' ? 'Live: changes on your other devices show up here' : live === 'connecting' ? 'Reconnecting…' : 'Offline'}>
                <span className="live-dot" aria-hidden="true" />
                <span className="live-label">{live === 'live' ? 'Live' : live === 'connecting' ? 'Syncing' : 'Offline'}</span>
              </span>
              <button type="button" className="icon-btn" onClick={() => setPalette(true)} aria-label="Search or act (⌘K)" title="Search or act (⌘K)">
                <Icon name="search" size={19} />
              </button>
              <button type="button" className="icon-btn" onClick={onPrivacy} aria-pressed={privacy} aria-label="Hide amounts (H)" title={privacy ? 'Show amounts (H)' : 'Hide amounts (H)'}>
                <Icon name={privacy ? 'eyeOff' : 'eye'} size={19} />
              </button>
              <button type="button" className="btn btn--primary bar-trade" onClick={() => setDialog({ kind: 'trade', side: 'buy' })} aria-label="Record a trade (B)">
                <Icon name="plus" size={16} stroke={2} /> <span>Trade</span>
              </button>
              <a href="#/settings" className="avatar" aria-label={`Settings, signed in as ${user.displayName}`} aria-current={view === 'settings' ? 'page' : undefined}>
                {user.displayName.slice(0, 1).toUpperCase()}
              </a>
            </div>
          </div>
        </header>

        <main id="main" className="content" tabIndex={-1}>
          {view === 'overview' && <Overview go={go} />}
          {view === 'investments' && <Investments />}
          {view === 'money' && <MoneyView section={section} account={account} go={go} />}
          {view === 'research' && <Markets section={marketSection} />}
          {view === 'journal' && <Journal />}
          {view === 'settings' && <Settings section={settingsSection} user={user} onUser={onUser} theme={theme} onTheme={onTheme} privacy={privacy} onPrivacy={onPrivacy} onSignOut={onSignOut} />}
        </main>

        <nav className="tabbar" aria-label="Main">
          {NAV.map((n) => (
            <a key={n.view} href={`#/${n.view}`} className="tab" aria-current={view === n.view ? 'page' : undefined}>
              <Icon name={n.icon} size={23} stroke={view === n.view ? 2 : 1.6} />
              <span>{n.short ?? n.label}</span>
            </a>
          ))}
        </nav>

        <DialogHost spec={dialog} onClose={() => setDialog(null)} />
        <CommandPalette open={palette} onClose={() => setPalette(false)} go={go} act={setDialog} onPrivacy={onPrivacy} />
        <ToastRegion toasts={toasts} onDismiss={dismiss} />
      </div>
    </ActionsProvider>
  )
}
