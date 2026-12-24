// Hiding amounts. The formatters in format.ts ask here before they write a figure, so a hidden amount never reaches
// the page: there is nothing to read through, copy or have read aloud. Figures are hidden unless they are public
// market data, which uses `price`, `pct` and `marketTone` and always shows.

let hidden = false

export const isHidden = () => hidden
/** Set before the app draws again; see usePrivacy. */
export const setHidden = (on: boolean) => {
  hidden = on
}

/** Always the same length, so it says nothing about the size of what it covers. */
export const DOTS = '•••••'

/** The last 4 digits of an account. */
export const last4 = (mask: string) => (hidden ? '••••' : mask)

/** A finished sentence with figures in it, such as an insight or an activity line. Dates and counts stay. */
export function hideIn(text: string): string {
  if (!hidden) return text
  return text
    .replace(/([₦$])\s?\d+(?:,\d{3})*(?:\.\d+)?/g, `$1${DOTS}`)
    .replace(/\d+(?:,\d{3})*(?:\.\d+)?%/g, '••%')
    .replace(/\b(Bought|Sold) \d+(?:,\d{3})*(?:\.\d+)?/g, `$1 ${DOTS}`)
    .replace(/: \d+(?:,\d{3})*(?:\.\d+)? @ avg \d+(?:,\d{3})*(?:\.\d+)?/g, `: ${DOTS} @ avg ${DOTS}`)
    .replace(/\d+(?:\.\d+)? (months|times)\b/g, `•• $1`)
}
