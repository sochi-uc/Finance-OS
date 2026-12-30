import type { Notice } from '../api/types'
import { hideIn } from '../lib/privacy'
import { useApp } from '../state/actions'
import type { Go } from '../state/prefs'
import Icon from '../ui/Icon'
import { follow, noticeIcon } from './Notices'

/** Greets you by name and says what matters now: what needs you first, and always something that is going well. */
export default function Today({ name, go }: { name: string; go: Go }) {
  const { notices, open } = useApp()
  const hour = new Date().getHours()
  const hello = hour < 5 ? 'Still up' : hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening'
  const all = (notices?.groups ?? []).flatMap((g) => g.items.map((n) => ({ n, group: g.key })))
  const byNeed = [...all].filter((x) => x.group !== 'ideas').sort((a, b) => a.n.priority - b.n.priority)
  const win = byNeed.find((x) => x.n.tone === 'good')
  const top = byNeed.slice(0, 3)
  if (win && !top.includes(win)) top.splice(2, 1, win)
  const urgent = all.filter((x) => x.n.priority === 1).length
  const line = !notices
    ? 'Getting today ready.'
    : urgent
      ? `${urgent === 1 ? 'One thing needs' : `${urgent} things need`} you today. The rest is in hand.`
      : win
        ? 'Nothing urgent, and something to be pleased about.'
        : 'Nothing needs you right now.'

  return (
    <section className="today" aria-label="Today">
      <div className="today-head">
        <div>
          <h2 className="today-hello">
            {hello}, {name.trim().split(/\s+/)[0]}
          </h2>
          <p className="today-line">{line}</p>
        </div>
        {all.length > 0 && (
          <button type="button" className="link-btn" onClick={() => open({ kind: 'notices' })}>
            See all {all.length} <Icon name="right" size={14} />
          </button>
        )}
      </div>
      {top.length > 0 && (
        <ul className="today-cards">
          {top.map(({ n, group }) => (
            <li key={n.key}>
              <Tile n={n} icon={noticeIcon(group, n)} onOpen={() => follow(n, go)} />
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

function Tile({ n, icon, onOpen }: { n: Notice; icon: string; onOpen: () => void }) {
  return (
    <button type="button" className={`today-card notice--${n.tone}`} onClick={onOpen}>
      <span className="notice-icon" aria-hidden="true">
        <Icon name={icon} size={18} stroke={1.8} />
      </span>
      <span className="today-text">
        <span className="today-title">{hideIn(n.title)}</span>
        <span className="today-body">{hideIn(n.body)}</span>
      </span>
    </button>
  )
}
