import type { User } from '../api/types'
import type { SettingsSection, Theme } from '../state/prefs'
import { Card, Segmented, Tabs } from '../ui/Bits'
import { Setting, Switch } from '../ui/inputs'
import BankEmail from './settings/BankEmail'
import DataTools from './settings/Data'
import MarketSettings from './settings/MarketSettings'
import Security from './settings/Security'

const SECTIONS: { value: SettingsSection; label: string }[] = [
  { value: 'general', label: 'General' },
  { value: 'email', label: 'Email' },
  { value: 'markets', label: 'Markets' },
  { value: 'security', label: 'Security' },
  { value: 'data', label: 'Data' },
]

export default function Settings({ section, user, onUser, theme, onTheme, privacy, onPrivacy, onSignOut }: {
  section: SettingsSection
  user: User
  onUser: (u: User) => void
  theme: Theme
  onTheme: (t: Theme) => void
  privacy: boolean
  onPrivacy: () => void
  onSignOut: () => void
}) {
  return (
    <div className="page page--narrow">
      <header className="page-head">
        <div>
          <h1 className="page-title">Settings</h1>
          <p className="page-sub">Set the app up your way</p>
        </div>
      </header>

      <Tabs<SettingsSection> label="Settings" value={section} href={(s) => `#/settings/${s}`} options={SECTIONS} />

      {section === 'general' && (
        <>
          <Card title="Appearance">
            <Setting title="Theme" note="Auto follows your device.">
              <Segmented label="Theme" value={theme} onChange={onTheme} options={[{ value: 'system', label: 'Auto' }, { value: 'light', label: 'Light' }, { value: 'dark', label: 'Dark' }]} />
            </Setting>
            <Setting title="Hide amounts" note={<>Puts dots in place of your balances, amounts, units, returns and charts. Public prices still show.<span className="keys-only"> Shortcut: H</span></>}>
              <Switch label="Hide amounts" on={privacy} onChange={onPrivacy} />
            </Setting>
          </Card>
        </>
      )}
      {section === 'email' && <BankEmail />}
      {section === 'markets' && <MarketSettings />}
      {section === 'security' && <Security user={user} onUser={onUser} onSignOut={onSignOut} />}
      {section === 'data' && <DataTools />}
    </div>
  )
}
