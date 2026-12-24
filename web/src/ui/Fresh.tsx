import { useEffect, useState } from 'react'
import type { Feed, FeedKey } from '../api/types'
import { ago, dayTime } from '../lib/format'
import { useApp } from '../state/actions'
import Icon from './Icon'

/** Re-renders every half minute so "2 minutes ago" stays true while the page sits open. */
function useNow() {
  const [, tick] = useState(0)
  useEffect(() => {
    const t = setInterval(() => tick((n) => n + 1), 30_000)
    return () => clearInterval(t)
  }, [])
}

/** When a feed was last checked. A failed check says so in words, never by colour alone. */
export function Fresh({ feed: key, prefix }: { feed: FeedKey; prefix?: string }) {
  const { market } = useApp()
  useNow()
  const feed: Feed | undefined = market.market?.feeds.find((f) => f.key === key)
  if (market.refreshing) return <span className="fresh">Checking now…</span>
  if (!feed) return <span className="fresh">{market.failed ? 'Couldn’t load prices' : 'Loading prices…'}</span>
  if (!feed.checkedAt) return <span className="fresh">{feed.ok ? 'Waiting for the first update' : `${feed.source} isn’t answering`}</span>
  return (
    <span className={`fresh${feed.ok ? '' : ' fresh--stale'}`} title={`${feed.source}, checked ${dayTime(feed.checkedAt)}`}>
      {!feed.ok && <Icon name="alert" size={14} />}
      {feed.ok ? `${prefix ? `${prefix} updated` : 'Updated'} ${ago(feed.checkedAt)}` : `${feed.source} isn’t answering, last update ${ago(feed.checkedAt)}`}
    </span>
  )
}

export function RefreshButton({ label = 'Refresh' }: { label?: string }) {
  const { market, toast } = useApp()
  return (
    <button
      type="button"
      className="btn"
      disabled={market.refreshing}
      onClick={async () => {
        try {
          if (!(await market.refresh())) toast('Already checked in the last minute')
        } catch (err) {
          toast((err as Error).message, 'error')
        }
      }}
    >
      <Icon name="repeat" size={16} className={market.refreshing ? 'is-spinning' : undefined} />
      {market.refreshing ? 'Checking' : label}
    </button>
  )
}
