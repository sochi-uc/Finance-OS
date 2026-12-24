import { useState } from 'react'
import { api } from '../api/client'
import { useApp, type DialogSpec } from '../state/actions'
import type { Go } from '../state/prefs'
import Dialog from '../ui/Dialog'
import Icon from '../ui/Icon'

/** Opens the statement upload from anywhere. It needs your accounts first; with none yet, adding one is the first step. */
export function useImport() {
  const { open, toast } = useApp()
  const [busy, setBusy] = useState(false)
  const start = async () => {
    setBusy(true)
    try {
      const accounts = await api.accounts()
      open(accounts.length ? { kind: 'import', accounts } : { kind: 'account' })
    } catch (err) {
      toast((err as Error).message, 'error')
    } finally {
      setBusy(false)
    }
  }
  return { busy, start }
}

/** Everything you can put into the app, in one list. The + in the bar opens it. */
export default function AddMenu({ onClose, go }: { onClose: () => void; go: Go }) {
  const { data, open } = useApp()
  const statement = useImport()
  const ask = (spec: DialogSpec) => () => open(spec)
  const rows = [
    { icon: 'investments', title: 'Buy shares', note: 'A trade in Lagos or the US', run: ask({ kind: 'trade', side: 'buy' }) },
    { icon: 'cash', title: 'Sell shares', note: data.holdings.length ? 'All or part of what you hold' : 'You don’t hold any yet', run: ask({ kind: 'trade', side: 'sell' }), off: !data.holdings.length },
    { icon: 'upload', title: 'Import a bank statement', note: 'PDF or CSV from your bank', run: () => void statement.start(), busy: statement.busy },
    { icon: 'swap', title: 'Buy dollars', note: 'Turn Naira into dollars', run: ask({ kind: 'fund' }) },
    { icon: 'research', title: 'Add to your watchlist', note: 'A share to follow before you buy', run: ask({ kind: 'watch' }) },
    {
      icon: 'journal',
      title: 'Write a note',
      note: 'What you’re thinking, and why',
      run: () => {
        onClose()
        go('journal', 'notes')
      },
    },
  ]
  return (
    <Dialog open onClose={onClose} size="sm" title="Add">
      <ul className="rows add-rows">
        {rows.map((r) => (
          <li key={r.title}>
            <button type="button" className="row" onClick={r.run} disabled={r.off || r.busy} aria-busy={r.busy}>
              <span className="add-icon" aria-hidden="true">
                <Icon name={r.icon} size={19} />
              </span>
              <span className="row-main">
                <span className="row-title">{r.title}</span>
                <span className="row-sub">{r.note}</span>
              </span>
              <Icon name="right" size={16} className="go-mark" />
            </button>
          </li>
        ))}
      </ul>
    </Dialog>
  )
}
