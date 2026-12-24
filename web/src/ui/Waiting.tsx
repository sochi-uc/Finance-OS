import type { CSSProperties } from 'react'

// The shape of what is coming, in place of a spinner in an empty page.

const bar = (inlineSize: string | number, blockSize = 14): CSSProperties => ({ inlineSize, blockSize })

/** Rows of a list: a name with a line under it, and an amount. */
export function WaitingRows({ rows = 6, label }: { rows?: number; label: string }) {
  return (
    <div className="waiting-rows" role="status" aria-label={label}>
      {Array.from({ length: rows }, (_, i) => (
        <div key={i} aria-hidden="true">
          <span>
            <span className="ghost" style={bar(`${[62, 48, 70, 55][i % 4]}%`)} />
            <span className="ghost" style={bar(`${[34, 28, 40][i % 3]}%`, 11)} />
          </span>
          <span className="ghost" style={bar(72)} />
        </div>
      ))}
    </div>
  )
}

/** The whole app before its first answer: a headline figure, a chart and a card. */
export function WaitingApp() {
  return (
    <div className="shell" role="status" aria-label="Loading your portfolio">
      <div className="bar">
        <div className="bar-in" />
      </div>
      <div className="content" aria-hidden="true">
        <div className="waiting-app">
          <span className="ghost" style={bar(90)} />
          <span className="ghost" style={bar('min(320px, 70%)', 48)} />
          <span className="ghost" style={bar(180)} />
          <span className="waiting-block" />
          <span className="waiting-block" />
        </div>
      </div>
      <div className="tabbar" aria-hidden="true">
        <span className="tab" />
      </div>
    </div>
  )
}
