import { Fragment, useEffect, useMemo, useRef, useState } from 'react'
import type { DialogSpec } from '../state/actions'
import type { Go } from '../state/prefs'
import Icon from '../ui/Icon'
import { useImport } from './AddMenu'

interface Command {
  id: string
  label: string
  group: 'Do' | 'Go to'
  icon: string
  /** Other words people use for it. Searched, never shown. */
  words: string
  hint?: string
  run: () => void
}

/** ⌘K launcher: every page and action, fuzzy-filtered, fully keyboard driven. */
export default function CommandPalette({ open, onClose, go, act, privacy, onPrivacy }: {
  open: boolean
  onClose: () => void
  go: Go
  act: (d: DialogSpec) => void
  privacy: boolean
  onPrivacy: () => void
}) {
  const ref = useRef<HTMLDialogElement>(null)
  const input = useRef<HTMLInputElement>(null)
  const [q, setQ] = useState('')
  const [active, setActive] = useState(0)
  const statement = useImport()

  const commands = useMemo<Command[]>(
    () => [
      { id: 'buy', label: 'Buy shares', group: 'Do', icon: 'investments', words: 'trade stock add', hint: 'B', run: () => act({ kind: 'trade', side: 'buy' }) },
      { id: 'sell', label: 'Sell shares', group: 'Do', icon: 'cash', words: 'trade stock', run: () => act({ kind: 'trade', side: 'sell' }) },
      { id: 'import', label: 'Import a bank statement', group: 'Do', icon: 'upload', words: 'pdf csv upload', run: () => void statement.start() },
      { id: 'fund', label: 'Buy dollars', group: 'Do', icon: 'swap', words: 'usd fund wallet', run: () => act({ kind: 'fund' }) },
      { id: 'convert', label: 'Change dollars to Naira', group: 'Do', icon: 'swap', words: 'usd convert sell ngn', run: () => act({ kind: 'convert' }) },
      { id: 'note', label: 'Write a note', group: 'Do', icon: 'journal', words: 'journal thought', run: () => go('journal', 'notes') },
      { id: 'watch', label: 'Add to your watchlist', group: 'Do', icon: 'research', words: 'research follow share', run: () => act({ kind: 'watch' }) },
      { id: 'budget', label: 'Add a budget line', group: 'Do', icon: 'budget', words: 'plan monthly', run: () => act({ kind: 'budget' }) },
      { id: 'balances', label: 'Edit cash and debts', group: 'Do', icon: 'pencil', words: 'set balances owe loan', run: () => act({ kind: 'balances' }) },
      { id: 'prices', label: 'Type a price', group: 'Do', icon: 'pencil', words: 'update prices', run: () => act({ kind: 'prices' }) },
      { id: 'fx', label: 'Update the exchange rate', group: 'Do', icon: 'globe', words: 'fx dollar naira', run: () => act({ kind: 'fx' }) },
      { id: 'privacy', label: privacy ? 'Show amounts' : 'Hide amounts', group: 'Do', icon: privacy ? 'eye' : 'eyeOff', words: 'privacy private', hint: 'H', run: onPrivacy },
      { id: 'g-o', label: 'Overview', group: 'Go to', icon: 'overview', words: 'home net worth', hint: '1', run: () => go('overview') },
      { id: 'g-i', label: 'Investments', group: 'Go to', icon: 'investments', words: 'shares stocks portfolio', hint: '2', run: () => go('investments') },
      { id: 'g-m', label: 'Accounts', group: 'Go to', icon: 'card', words: 'money cash bank wallet', hint: '3', run: () => go('money', 'cash') },
      { id: 'g-b', label: 'Budget', group: 'Go to', icon: 'budget', words: 'plan income', run: () => go('money', 'budget') },
      { id: 'g-sp', label: 'Spending', group: 'Go to', icon: 'card', words: 'where money goes categories', run: () => go('money', 'spending') },
      { id: 'g-a', label: 'Bank activity', group: 'Go to', icon: 'repeat', words: 'transactions payments', run: () => go('money', 'activity') },
      { id: 'g-c', label: 'Checks', group: 'Go to', icon: 'check', words: 'reconcile match imports', run: () => go('money', 'reconcile') },
      { id: 'g-r', label: 'Watchlist', group: 'Go to', icon: 'research', words: 'markets research ngx', hint: '4', run: () => go('research', 'watchlist') },
      { id: 'g-n', label: 'News', group: 'Go to', icon: 'news', words: 'headlines', run: () => go('research', 'news') },
      { id: 'g-j', label: 'Notes', group: 'Go to', icon: 'journal', words: 'journal', hint: '5', run: () => go('journal', 'notes') },
      { id: 'g-t', label: 'Trades', group: 'Go to', icon: 'journal', words: 'ledger transactions history', run: () => go('journal', 'trades') },
      { id: 'g-h', label: 'Changes', group: 'Go to', icon: 'journal', words: 'activity history log', run: () => go('journal', 'changes') },
      { id: 'g-s', label: 'Settings', group: 'Go to', icon: 'settings', words: 'theme dark light', run: () => go('settings') },
      { id: 'g-e', label: 'Connect Gmail', group: 'Go to', icon: 'settings', words: 'email bank alerts', run: () => go('settings', 'email') },
      { id: 'g-k', label: 'Password and sign-in', group: 'Go to', icon: 'key', words: 'security settings', run: () => go('settings', 'security') },
    ],
    // `statement.start` only reaches for things that never change.
    [act, go, privacy, onPrivacy],
  )

  const results = useMemo(() => {
    const t = q.trim().toLowerCase()
    if (!t) return commands
    const plain = commands.filter((c) => t.split(/\s+/).every((w) => `${c.label} ${c.words}`.toLowerCase().includes(w)))
    if (plain.length) return plain
    // Nothing contains it: letters in the right order are close enough for a typing slip.
    return commands.filter((c) => {
      let i = 0
      for (const ch of c.label.toLowerCase()) if (ch === t[i]) i++
      return i === t.length
    })
  }, [q, commands])

  useEffect(() => {
    const el = ref.current
    if (!el) return
    if (open && !el.open) {
      setQ('')
      setActive(0)
      el.showModal()
      input.current?.focus()
    } else if (!open && el.open) el.close()
  }, [open])

  const exec = (c?: Command) => {
    if (!c) return
    onClose()
    requestAnimationFrame(c.run)
  }

  return (
    <dialog
      ref={ref}
      className="palette"
      aria-label="Command menu"
      onCancel={(e) => {
        e.preventDefault()
        onClose()
      }}
      onClick={(e) => e.target === ref.current && onClose()}
    >
      <div className="palette-search">
        <Icon name="search" size={18} />
        <input
          ref={input}
          value={q}
          onChange={(e) => {
            setQ(e.target.value)
            setActive(0)
          }}
          placeholder="What do you need?"
          aria-label="Search the app"
          enterKeyHint="go"
          role="combobox"
          aria-expanded="true"
          aria-controls="palette-list"
          aria-activedescendant={results[active] ? `cmd-${results[active].id}` : undefined}
          onKeyDown={(e) => {
            if (e.key === 'ArrowDown') (e.preventDefault(), setActive((a) => Math.min(results.length - 1, a + 1)))
            else if (e.key === 'ArrowUp') (e.preventDefault(), setActive((a) => Math.max(0, a - 1)))
            else if (e.key === 'Enter') (e.preventDefault(), exec(results[active]))
          }}
        />
        <kbd className="keys-only">esc</kbd>
        <button type="button" className="link-btn palette-cancel" onClick={onClose}>
          Cancel
        </button>
      </div>
      <ul id="palette-list" role="listbox" className="palette-list">
        {results.length === 0 && <li className="muted pad">Nothing called “{q.trim()}”. Try a word like buy, budget or news.</li>}
        {results.map((c, i) => (
          <Fragment key={c.id}>
            {c.group !== results[i - 1]?.group && (
              <li className="palette-group" role="presentation">
                {c.group}
              </li>
            )}
            <li
              id={`cmd-${c.id}`}
              role="option"
              aria-selected={i === active}
              className={`palette-item${i === active ? ' is-active' : ''}`}
              onPointerMove={() => setActive(i)}
              onClick={() => exec(c)}
            >
              <Icon name={c.icon} size={17} />
              <span>{c.label}</span>
              {c.hint && <kbd>{c.hint}</kbd>}
            </li>
          </Fragment>
        ))}
      </ul>
    </dialog>
  )
}
