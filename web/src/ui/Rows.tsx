import type { ReactNode } from 'react'
import { useGlide } from './motion'

/** A list whose items glide to their new place when one is added, removed or moved. */
export function Rows({ children, className }: { children: ReactNode; className: string }) {
  const ref = useGlide<HTMLUListElement>()
  return (
    <ul ref={ref} className={className}>
      {children}
    </ul>
  )
}
