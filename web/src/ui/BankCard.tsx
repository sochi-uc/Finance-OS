import { useId, type ReactNode } from 'react'
import { last4 } from '../lib/privacy'
import type { Account } from '../api/types'

// Card fronts drawn in SVG after each bank's real card. The art never carries a card number, expiry or
// name: the app only knows the last digits of the account number, so that is all a card can show.
// Bank and network marks belong to their owners and are used only to tell accounts apart.

const W = 340
const H = 214

type Art = 'uba' | 'access' | 'opay' | 'plain'

function artFor(institution: string): Art {
  const t = institution.toLowerCase()
  if (/\buba\b|united bank for africa/.test(t)) return 'uba'
  if (/\baccess\b/.test(t)) return 'access'
  if (/\bopay\b/.test(t)) return 'opay'
  return 'plain'
}

/** The colour a card throws on the surface it lies on. */
const TINT: Record<Art, string> = { uba: '#d0121e', access: '#f58634', opay: '#1dcf9f', plain: '#7483a6' }

export const cardTint = (a: Pick<Account, 'institution' | 'name'>) => TINT[artFor(a.institution || a.name)]

/** The front of the card for an account. Decorative: the control around it carries the accessible name. */
export function CardArt({ account }: { account: Pick<Account, 'institution' | 'name' | 'mask' | 'kind'> }) {
  const id = useId()
  const art = artFor(account.institution || account.name)
  return (
    <svg className={`bankcard-art bankcard-art--${art}`} viewBox={`0 0 ${W} ${H}`} aria-hidden="true" focusable="false">
      <defs>
        <clipPath id={`${id}c`}>
          <rect width={W} height={H} rx="14" />
        </clipPath>
        <linearGradient id={`${id}chip`} x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#f3dc9d" />
          <stop offset=".5" stopColor="#c99a45" />
          <stop offset="1" stopColor="#e9c87e" />
        </linearGradient>
      </defs>
      <g clipPath={`url(#${id}c)`}>
        {art === 'uba' && <Uba id={id} mask={account.mask} />}
        {art === 'access' && <Access id={id} mask={account.mask} />}
        {art === 'opay' && <Opay id={id} mask={account.mask} />}
        {art === 'plain' && <Plain id={id} account={account} />}
      </g>
      <rect x=".5" y=".5" width={W - 1} height={H - 1} rx="13.5" fill="none" className="bankcard-edge" />
    </svg>
  )
}

// ------------------------------------------------------------------ shared parts

function Chip({ x, y, id }: { x: number; y: number; id: string }) {
  return (
    <g transform={`translate(${x} ${y})`}>
      <rect width="42" height="32" rx="5" fill={`url(#${id}chip)`} />
      <path
        d="M0 10.5h12.5M0 21.5h12.5M29.5 10.5H42M29.5 21.5H42M12.5 0v5c0 3 2 3 2 6v10c0 3-2 3-2 6v5M29.5 0v5c0 3-2 3-2 6v10c0 3 2 3 2 6v5"
        fill="none"
        stroke="#7a5a1e"
        strokeOpacity=".75"
        strokeWidth="1"
      />
    </g>
  )
}

function Contactless({ x, y, color }: { x: number; y: number; color: string }) {
  return (
    <path
      transform={`translate(${x} ${y})`}
      d="M0 5.5a8 8 0 0 1 0 7M4 3.2a12 12 0 0 1 0 11.6M8 1a16 16 0 0 1 0 16M12 -1.2a20 20 0 0 1 0 20.4"
      fill="none"
      stroke={color}
      strokeWidth="1.9"
      strokeLinecap="round"
    />
  )
}

function Digits({ mask, x, y, fill }: { mask: string; x: number; y: number; fill: string }) {
  if (!mask) return null
  return (
    <text x={x} y={y} fill={fill} className="bankcard-digits">
      •••• {last4(mask)}
    </text>
  )
}

function Verve({ x, y, scale = 1 }: { x: number; y: number; scale?: number }) {
  return (
    <g transform={`translate(${x} ${y}) scale(${scale})`}>
      <circle cx="13" cy="13" r="13" fill="#e2231a" />
      <path d="M5.5 6.5h5l3.3 9.5 4.2-9.5h4.6L15.5 21h-4Z" fill="#fff" />
      <text x="22.5" y="21" fill="#0b3a5b" className="bankcard-verve" textLength="44" lengthAdjust="spacingAndGlyphs">
        erve
      </text>
    </g>
  )
}

function Mastercard({ x, y }: { x: number; y: number }) {
  return (
    <g transform={`translate(${x} ${y})`}>
      <circle cx="18" cy="18" r="18" fill="#eb001b" />
      <circle cx="40" cy="18" r="18" fill="#f79e1b" />
      <path d="M29 3.75a18 18 0 0 1 0 28.5 18 18 0 0 1 0-28.5Z" fill="#ff5f00" />
    </g>
  )
}

// ------------------------------------------------------------------ fronts

/** UBA debit Mastercard: folded red facets, white wordmark top right, circles bottom right. */
function Uba({ id, mask }: { id: string; mask: string }) {
  return (
    <>
      <defs>
        <linearGradient id={`${id}bg`} x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#e3131f" />
          <stop offset=".5" stopColor="#c20d18" />
          <stop offset="1" stopColor="#8f0a12" />
        </linearGradient>
        <linearGradient id={`${id}f1`} x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#ff5a5f" stopOpacity=".6" />
          <stop offset="1" stopColor="#ff5a5f" stopOpacity="0" />
        </linearGradient>
        <linearGradient id={`${id}f2`} x1="1" y1="0" x2="0" y2="1">
          <stop offset="0" stopColor="#4d0207" stopOpacity=".6" />
          <stop offset="1" stopColor="#4d0207" stopOpacity="0" />
        </linearGradient>
      </defs>
      <rect width={W} height={H} fill={`url(#${id}bg)`} />
      <path d="M96 0h72l-20 62Z" fill={`url(#${id}f1)`} />
      <path d="M168 0h84l-46 78-58-16Z" fill={`url(#${id}f2)`} />
      <path d="M148 62l58 16-34 52Z" fill={`url(#${id}f1)`} />
      <path d="M252 0h88v66l-134 12Z" fill={`url(#${id}f1)`} opacity=".45" />
      <path d="M340 66v84l-134-72Z" fill={`url(#${id}f2)`} />
      <path d="M0 118l62 34L0 214Z" fill={`url(#${id}f1)`} opacity=".8" />
      <path d="M62 152l54-22 20 84H0Z" fill={`url(#${id}f2)`} />
      <path d="M116 130l56 0-36 84Z" fill={`url(#${id}f1)`} opacity=".7" />
      <path d="M172 130l98 34-134 50Z" fill={`url(#${id}f2)`} />
      <path d="M206 78l64 86-98-34Z" fill={`url(#${id}f1)`} opacity=".55" />
      <path d="M270 164l70-14v64H136Z" fill={`url(#${id}f1)`} opacity=".3" />
      <text x="22" y="34" fill="#fff" fillOpacity=".88" className="bankcard-small">
        Debit
      </text>
      <text x="222" y="42" fill="#fff" className="bankcard-uba" textLength="58" lengthAdjust="spacingAndGlyphs">
        UBA
      </text>
      <path d="M286 42l8-22c1.5 9 5 16 11 22Z" fill="#fff" />
      <path d="M297 16h21l-6 26c-8-7-13.5-15.5-15-26Z" fill="#fff" />
      <Chip x={26} y={72} id={id} />
      <Contactless x={298} y={58} color="#fff" />
      <Digits mask={mask} x={26} y={146} fill="#fff" />
      <Mastercard x={262} y={160} />
    </>
  )
}

/** Access Verve: white with pale diagonal bars, one orange stroke, navy italic wordmark. */
function Access({ id, mask }: { id: string; mask: string }) {
  return (
    <>
      <rect width={W} height={H} fill="#fdfdfe" />
      <g stroke="#e7e9ee" strokeWidth="13">
        {[0, 1, 2, 3, 4, 5, 6, 7, 8, 9].map((i) => (
          <path key={i} d={`M${340 + i * 32} -6 L${122 + i * 32} 220`} />
        ))}
      </g>
      <path d="M300 -6 82 220" stroke="#f58634" strokeWidth="8" />
      <g fill="none" stroke="#f58634" strokeWidth="3">
        <path d="M34 18 48 32 34 46 20 32l10-10" />
        <path d="M34 25.5 40.5 32 34 38.5 27.5 32l3-3" />
      </g>
      <text x="56" y="39" fill="#0a3a82" className="bankcard-access" textLength="84" lengthAdjust="spacingAndGlyphs">
        access
      </text>
      <Chip x={26} y={76} id={id} />
      <Digits mask={mask} x={26} y={150} fill="#1b2433" />
      <Verve x={242} y={172} scale={1.12} />
    </>
  )
}

const NAVY = '#210f60'
const MINT = '#1dcf9f'

/** OPay Verve: pale card with a line-drawn Nigerian skyline over a navy ground. */
function Opay({ id, mask }: { id: string; mask: string }) {
  return (
    <>
      <defs>
        <linearGradient id={`${id}p`} x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#0c9f78" />
          <stop offset="1" stopColor="#2be0ae" />
        </linearGradient>
      </defs>
      <rect width={W} height={H} fill="#f3f3f5" />

      <path d="M16 62V34a18 18 0 1 1 18 18h-8v2a8 8 0 0 1-8 8Zm18-18.5a9.5 9.5 0 1 0 0-19 9.5 9.5 0 0 0 0 19Z" fill={`url(#${id}p)`} fillRule="evenodd" />
      <text x="62" y="44" fill={NAVY} className="bankcard-opay" textLength="80" lengthAdjust="spacingAndGlyphs">
        OPay
      </text>
      <Verve x={250} y={18} scale={1.08} />
      <text x="323" y="60" fill={NAVY} className="bankcard-debit" textAnchor="end">
        DEBIT
      </text>
      <path d="m30 78-6 6 6 6" fill="none" stroke={NAVY} strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" />
      <Chip x={40} y={68} id={id} />

      {/* clouds, birds, specks */}
      <g fill={MINT} stroke={NAVY} strokeWidth="1">
        <path d="M205 34h12a3.5 3.5 0 0 0 0-7 5 5 0 0 0-9.5-.5A3.9 3.9 0 0 0 205 34Z" />
        <path d="M101 74h12a3.5 3.5 0 0 0 0-7 5 5 0 0 0-9.5-.5A3.9 3.9 0 0 0 101 74Z" />
      </g>
      <g fill="none" stroke={NAVY} strokeWidth="1.3" strokeLinecap="round">
        <path d="m160 80 4-2.5 4 2.5 4-2.5 4 2.5M246 70l4-2.5 4 2.5 4-2.5 4 2.5M268 126l4-2.5 4 2.5 4-2.5 4 2.5" />
      </g>
      <g fill={NAVY}>
        {[[140, 62], [190, 52], [226, 66], [204, 86], [238, 106], [132, 102], [284, 92], [312, 104]].map(([x, y]) => (
          <circle key={`${x}-${y}`} cx={x} cy={y} r="1.3" />
        ))}
      </g>

      <Digits mask={mask} x={26} y={128} fill={NAVY} />

      {/* stadium */}
      <g stroke={NAVY} strokeWidth="1.1" fill={MINT}>
        <path d="M8 178c0-9 20-15 46-15s46 6 46 15l-5 21H13Z" />
        <path d="M14 178c4-5 20-8.5 40-8.5s36 3.5 40 8.5" fill="#f3f3f5" />
        <path d="M22 175.5l3 23M36 172l2 27M54 170v29M72 172l-2 27M86 175.5l-3 23" fill="none" />
      </g>
      {/* gate */}
      <g stroke={NAVY} strokeWidth="1.1">
        <path d="M108 200c14-12 28-34 32-86h6v86Z" fill={MINT} />
        <path d="M232 200c-14-12-28-34-32-86h-6v86Z" fill={MINT} />
        <path d="M113 195c4-4 9-9 13-15h20v15ZM227 195c-4-4-9-9-13-15h-20v15Z" fill="#fff" />
        <path d="M146 152h48v48h-10v-34h-28v34h-10Z" fill={MINT} />
        <path d="m146 118 48 28M194 118l-48 28" fill="none" />
        <circle cx="170" cy="132" r="5" fill={MINT} />
        <circle cx="170" cy="158.5" r="3" fill="#fff" />
      </g>
      {/* cable bridge */}
      <g stroke={NAVY} strokeWidth="1" fill="none">
        <path d="M285 150 236 195M285 156l-37 39M285 162l-26 33M285 168l-15 27M291 150l49 45M291 156l37 39M291 162l26 33M291 168l15 27" stroke="#129c78" />
        <path d="M284 199v-50l4-5 4 5v50Z" fill={MINT} />
        <path d="M232 195h108v4H232Z" fill={MINT} />
      </g>
      <rect y="199" width={W} height="15" fill={NAVY} />
    </>
  )
}

/** Brokers, and banks without their own art yet: the same shape, clearly an account and not a bank card. */
function Plain({ id, account }: { id: string; account: Pick<Account, 'institution' | 'name' | 'mask' | 'kind'> }) {
  return (
    <>
      <defs>
        <linearGradient id={`${id}n`} x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#2f3548" />
          <stop offset="1" stopColor="#12151f" />
        </linearGradient>
      </defs>
      <rect width={W} height={H} fill={`url(#${id}n)`} />
      <path d="M0 176c52-6 74-46 122-50s66 24 108 4 58-62 110-74v158H0Z" fill="#fff" opacity=".05" />
      <path d="M0 176c52-6 74-46 122-50s66 24 108 4 58-62 110-74" fill="none" stroke="#fff" strokeOpacity=".28" strokeWidth="1.5" />
      <text x="24" y="42" fill="#fff" className="bankcard-plain">
        {(account.institution || account.name).slice(0, 18)}
      </text>
      <Digits mask={account.mask} x={24} y={150} fill="#fff" />
      <text x="24" y="190" fill="#fff" fillOpacity=".78" className="bankcard-small">
        {{ bank: 'Bank account', wallet: 'Wallet', broker: 'Broker cash', card: 'Card' }[account.kind] as ReactNode}
      </text>
    </>
  )
}
