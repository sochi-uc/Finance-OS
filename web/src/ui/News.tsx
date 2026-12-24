import type { NewsItem } from '../api/types'
import { ago } from '../lib/format'
import Icon from './Icon'

/** Headlines. Every one opens the publisher's own page in a new tab. */
export function NewsList({ items, compact = false }: { items: NewsItem[]; compact?: boolean }) {
  return (
    <ul className={`news${compact ? ' news--compact' : ''}`}>
      {items.map((n) => (
        <li key={n.id}>
          <a className="news-item" href={n.url} target="_blank" rel="noopener noreferrer">
            <span className="news-meta">
              <span className="strong">{n.source}</span>
              <span>{ago(n.publishedAt)}</span>
              {n.tickers.slice(0, 3).map((t) => (
                <span key={t} className="pill pill--accent">
                  {t}
                </span>
              ))}
              {n.topics.map((t) => (
                <span key={t} className="pill">
                  {t}
                </span>
              ))}
              <Icon name="external" size={14} className="news-out" />
            </span>
            <span className="news-title">
              {n.title}
              <span className="sr-only"> (opens in a new tab)</span>
            </span>
            {!compact && n.summary && <span className="news-summary">{n.summary}</span>}
          </a>
        </li>
      ))}
    </ul>
  )
}
