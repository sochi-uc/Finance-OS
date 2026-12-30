import { useMemo, useRef, useState } from 'react'
import { api } from '../api/client'
import type { BudgetCategory, BudgetLine, Holding, Market, Side, WatchItem } from '../api/types'
import { money, ngn, parseAmount, price, qty, typed, usd } from '../lib/format'
import { isHidden } from '../lib/privacy'
import { useApp, useSubmit, type DialogSpec } from '../state/actions'
import type { Go } from '../state/prefs'
import { BANKING_EVENT } from '../state/usePortfolio'
import { sessionLabel } from '../state/dayMove'
import { Delta, Field, Money, Segmented } from '../ui/Bits'
import { RangeBar, Sparkline } from '../ui/charts'
import Dialog, { FormDialog } from '../ui/Dialog'
import Icon from '../ui/Icon'
import { AmountInput, TickerInput, type Pick } from '../ui/inputs'
import Select from '../ui/Select'
import AddMenu from './AddMenu'
import { PositionFacts } from './Investments'
import NoticesPane from './Notices'
import { MIN_HISTORY, levelsAreOld } from './Research'
import { AccountDialog, ImportDialog } from './money/dialogs'

const isNum = (s: string) => Number.isFinite(parseAmount(s))
const n = (s: string) => parseAmount(s)
const opt = (s: string) => (s.trim() === '' ? undefined : parseAmount(s))

/** Renders whichever dialog is open. */
export function DialogHost({ spec, go, onClose }: { spec: DialogSpec; go: Go; onClose: () => void }) {
  const p = { onClose }
  const banked = () => window.dispatchEvent(new Event(BANKING_EVENT))
  switch (spec.kind) {
    case 'add':
      return <AddMenu {...p} go={go} />
    case 'notices':
      return <NoticesPane {...p} go={go} />
    case 'import':
      return <ImportDialog {...p} accounts={spec.accounts} onDone={banked} />
    case 'account':
      return <AccountDialog {...p} onDone={banked} />
    case 'position':
      return <PositionDialog {...p} holding={spec.holding} />
    case 'trade':
      return <TradeDialog {...p} side={spec.side} holding={spec.holding} ticker={spec.ticker} />
    case 'holding':
      return <HoldingDialog {...p} holding={spec.holding} />
    case 'prices':
      return <PricesDialog {...p} />
    case 'fund':
      return <FundDialog {...p} />
    case 'convert':
      return <ConvertDialog {...p} />
    case 'fx':
      return <FxDialog {...p} />
    case 'balances':
      return <BalancesDialog {...p} />
    case 'fee':
      return <FeeDialog {...p} />
    case 'budget':
      return <BudgetDialog {...p} line={spec.line} category={spec.category} />
    case 'watch':
      return <WatchDialog {...p} item={spec.item} />
    case 'dossier':
      return <DossierDialog {...p} item={spec.item} />
    case 'confirm':
      return <ConfirmDialog {...p} {...spec} />
  }
}

type P = { onClose: () => void }

// ------------------------------------------------------------------ one position

function PositionDialog({ onClose, holding }: P & { holding: Holding }) {
  const { data, market, open } = useApp()
  const h = data.holdings.find((x) => x.ticker === holding.ticker) ?? holding // stays current while it is open
  const quote = market.quote(h.ticker, h.market)
  return (
    <Dialog
      open
      onClose={onClose}
      title={h.ticker}
      subtitle={h.name}
      footer={
        <>
          <button type="button" className="btn btn--ghost" onClick={() => open({ kind: 'holding', holding: h })}>
            <Icon name="pencil" size={15} /> Edit
          </button>
          <span className="spacer" />
          <button type="button" className="btn" onClick={() => open({ kind: 'trade', side: 'sell', holding: h })}>
            Sell
          </button>
          <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'trade', side: 'buy', holding: h })}>
            Buy more
          </button>
        </>
      }
    >
      <div className="dossier">
        <div className="dossier-top">
          <div>
            <div className="label">Worth now</div>
            <Money className="dossier-price">{money(h.marketValue, h.currency)}</Money>
            <div className="row-actions">
              {quote ? (
                <>
                  <Delta value={quote.changePct} size="sm" />
                  <span className="muted small">{sessionLabel(quote.asOf)}</span>
                </>
              ) : (
                <span className="muted small">At the price you typed</span>
              )}
            </div>
          </div>
          {quote && quote.history.length >= MIN_HISTORY && <Sparkline series={quote.history} width={220} height={64} />}
        </div>
        <PositionFacts h={h} />
        {h.strategy && (
          <section>
            <h3 className="label">Why you own it</h3>
            <p>{h.strategy}</p>
          </section>
        )}
      </div>
    </Dialog>
  )
}

// ------------------------------------------------------------------ trade

function TradeDialog({ onClose, side: initialSide, holding, ticker: presetTicker }: P & { side: Side; holding?: Holding; ticker?: string }) {
  const { data, run, toast } = useApp()
  const [side, setSide] = useState<Side>(initialSide)
  const [ticker, setTicker] = useState(holding?.ticker ?? presetTicker ?? '')
  const [market, setMarket] = useState<Market>(holding?.market ?? 'NGX')
  const [units, setUnits] = useState('')
  const [price, setPrice] = useState(holding ? typed(holding.price) : '')
  const [settle, setSettle] = useState(true)
  const [note, setNote] = useState('')
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)

  const known = data.holdings.find((h) => h.ticker === ticker.trim().toUpperCase())
  const mkt = known?.market ?? market
  const ccy = mkt === 'US' ? 'USD' : 'NGN'
  const gross = isNum(units) && isNum(price) ? n(units) * n(price) : 0
  const fee = ccy === 'USD' ? gross * data.settings.usdFeeRate : 0
  const total = side === 'buy' ? gross + fee : gross - fee
  const available = ccy === 'USD' ? data.valuation.usdCash : data.valuation.ngnCash
  const pick = (p: Pick) => {
    setTicker(p.ticker)
    setMarket(p.market)
    setPrice(typed(p.price))
  }
  const each = isNum(price) && n(price) > 0 ? n(price) * (side === 'buy' && ccy === 'USD' ? 1 + data.settings.usdFeeRate : 1) : 0
  const most = side === 'sell' ? (known?.units ?? 0) : each > 0 ? available / each : 0
  // Shares trade whole in Lagos; US brokers sell fractions.
  const part = (share: number) => setUnits(typed(mkt === 'NGX' ? Math.floor(most * share) : Math.floor(most * share * 1e4) / 1e4))
  const short = side === 'buy' && (ccy === 'USD' || settle) && total > available
  const can = ticker.trim() !== '' && isNum(units) && n(units) > 0 && isNum(price) && n(price) > 0

  return (
    <FormDialog
      open
      onClose={onClose}
      title={side === 'buy' ? 'Buy' : 'Sell'}
      subtitle={known ? `${known.name} · you hold ${qty(known.units)}` : 'Record a trade'}
      submitLabel={side === 'buy' ? 'Buy' : 'Sell'}
      busy={busy}
      canSubmit={can}
      initialFocus={holding ? undefined : first}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(
            () => api.trade({ side, ticker: ticker.trim(), market: mkt, units: n(units), price: n(price), settleFromCash: settle, note }),
            { rethrowValidation: true },
          )
          if (ok) {
            toast(`${side === 'buy' ? 'Bought' : 'Sold'} ${qty(n(units))} ${ticker.toUpperCase()}`)
            onClose()
          }
          return ok
        })
      }
    >
      <Segmented
        label="Side"
        value={side}
        onChange={setSide}
        options={[
          { value: 'buy', label: 'Buy' },
          { value: 'sell', label: 'Sell' },
        ]}
      />
      <div className="form-row">
        <Field label="Ticker" error={errors.ticker}>
          <TickerInput ref={first} value={ticker} onChange={setTicker} onPick={pick} />
        </Field>
        <Field label="Market" error={errors.market}>
          {known ? (
            <input className="input" value={known.market === 'US' ? 'US · USD' : 'NGX · NGN'} readOnly />
          ) : (
            <Select
              label="Market"
              value={market}
              onChange={setMarket}
              options={[
                { value: 'NGX', label: 'NGX', hint: 'Naira' },
                { value: 'US', label: 'US', hint: 'Dollar' },
              ]}
            />
          )}
        </Field>
      </div>
      <div className="form-row">
        <Field label="Units" error={errors.units}>
          <AmountInput value={units} onChange={setUnits} placeholder="0" />
        </Field>
        <Field label="Price each" error={errors.price}>
          <AmountInput sign={ccy === 'USD' ? '$' : '₦'} value={price} onChange={setPrice} placeholder="0.00" />
        </Field>
      </div>
      {most > 0 && (
        <div className="chips" role="group" aria-label={side === 'sell' ? 'Sell part of what you hold' : 'Spend part of your cash'}>
          {[0.25, 0.5, 0.75, 1].map((share) => (
            <button key={share} type="button" className="chip-btn" onClick={() => part(share)}>
              {share === 1 ? (side === 'sell' ? 'All' : 'Max') : `${share * 100}%`}
            </button>
          ))}
          <span className="muted small">{side === 'sell' ? 'of what you hold' : 'of your cash'}</span>
        </div>
      )}
      {ccy === 'NGN' && (
        <label className="check">
          <input type="checkbox" checked={settle} onChange={(e) => setSettle(e.target.checked)} />
          <span>{side === 'buy' ? 'Pay from Naira cash' : 'Credit proceeds to Naira cash'}</span>
        </label>
      )}
      <Field label="Note" hint="Why this trade? It's saved to your ledger.">
        <input className="input" value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} />
      </Field>
      <div className="summary">
        <div>
          <span>{side === 'buy' ? 'Total cost' : 'Proceeds'}</span>
          <Money className="summary-big">{money(total, ccy, true)}</Money>
        </div>
        {ccy === 'USD' && (
          <div>
            <span>Fee ({(data.settings.usdFeeRate * 100).toFixed(1)}%)</span>
            <Money>{usd(fee)}</Money>
          </div>
        )}
        {(ccy === 'USD' || settle) && (
          <div className={short ? 'is-bad' : ''}>
            <span>Available</span>
            <Money>{money(available, ccy, true)}</Money>
          </div>
        )}
      </div>
    </FormDialog>
  )
}

// ------------------------------------------------------------------ positions

function HoldingDialog({ onClose, holding }: P & { holding?: Holding }) {
  const { run, toast } = useApp()
  const [ticker, setTicker] = useState(holding?.ticker ?? '')
  const [name, setName] = useState(holding?.name ?? '')
  const [market, setMarket] = useState<Market>(holding?.market ?? 'NGX')
  const [units, setUnits] = useState(holding ? typed(holding.units) : '')
  const [avg, setAvg] = useState(holding ? typed(holding.avgCost) : '')
  const [price, setPrice] = useState(holding ? typed(holding.price) : '')
  const [strategy, setStrategy] = useState(holding?.strategy ?? '')
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  const ccy = market === 'US' ? 'USD' : 'NGN'
  const can = ticker.trim() !== '' && isNum(units) && isNum(avg)
  const pick = (p: Pick) => {
    setTicker(p.ticker)
    setMarket(p.market)
    setPrice(typed(p.price))
    if (p.name) setName(p.name)
  }

  return (
    <FormDialog
      open
      onClose={onClose}
      title={holding ? `Edit ${holding.ticker}` : 'Add a position'}
      subtitle="Sets what you hold directly. To record a trade that moves cash, use Buy or Sell."
      submitLabel="Save"
      busy={busy}
      canSubmit={can}
      initialFocus={first}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(
            () => api.upsertHolding(ticker.trim(), { name, market, units: n(units), avgCost: n(avg), price: opt(price) ?? n(avg), strategy }),
            { rethrowValidation: true },
          )
          if (ok) {
            toast(holding ? 'Position updated' : 'Position added')
            onClose()
          }
          return ok
        })
      }
    >
      <div className="form-row">
        <Field label="Ticker" error={errors.ticker}>
          <TickerInput ref={first} value={ticker} onChange={setTicker} onPick={pick} readOnly={!!holding} />
        </Field>
        <Field label="Market" error={errors.market}>
          <Select label="Market" value={market} onChange={setMarket} options={[{ value: 'NGX', label: 'NGX', hint: 'Naira' }, { value: 'US', label: 'US', hint: 'Dollar' }]} />
        </Field>
      </div>
      <Field label="Name" error={errors.name}>
        <input className="input" value={name} onChange={(e) => setName(e.target.value)} maxLength={80} placeholder="Company name" />
      </Field>
      <div className="form-row form-row--3">
        <Field label="Units" error={errors.units}>
          <AmountInput value={units} onChange={setUnits} />
        </Field>
        <Field label="Avg cost" error={errors.avgCost}>
          <AmountInput sign={ccy === 'USD' ? '$' : '₦'} value={avg} onChange={setAvg} />
        </Field>
        <Field label="Last price" error={errors.price}>
          <AmountInput sign={ccy === 'USD' ? '$' : '₦'} value={price} onChange={setPrice} placeholder="= avg" />
        </Field>
      </div>
      <Field label="Strategy" error={errors.strategy} hint="One line on why you own it.">
        <input className="input" value={strategy} onChange={(e) => setStrategy(e.target.value)} maxLength={200} />
      </Field>
    </FormDialog>
  )
}

function PricesDialog({ onClose }: P) {
  const { data, run, toast } = useApp()
  const [prices, setPrices] = useState<Record<string, string>>(() => Object.fromEntries(data.holdings.map((h) => [h.ticker, typed(h.price)])))
  const { busy, errors, submit } = useSubmit()
  const changed = Object.entries(prices).filter(([t, v]) => isNum(v) && n(v) !== data.holdings.find((h) => h.ticker === t)?.price)

  return (
    <FormDialog
      open
      onClose={onClose}
      title="Update prices"
      subtitle={data.settings.autoPrices ? 'Listed names follow the exchange by themselves, so a price typed here for one of them is replaced at the next update.' : 'Mark positions to market. Only changed prices are sent.'}
      submitLabel={changed.length ? `Update ${changed.length}` : 'Update'}
      busy={busy}
      canSubmit={changed.length > 0}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(() => api.prices(Object.fromEntries(changed.map(([t, v]) => [t, n(v)]))), { rethrowValidation: true })
          if (ok) {
            toast('Prices updated')
            onClose()
          }
          return ok
        })
      }
    >
      {errors.prices && <p className="form-error">{errors.prices}</p>}
      <div className="price-grid">
        {data.holdings.map((h) => (
          <label key={h.ticker} className="price-row">
            <span className="price-ticker">{h.ticker}</span>
            <AmountInput sign={h.currency === 'USD' ? '$' : '₦'} value={prices[h.ticker] ?? ''} onChange={(v) => setPrices((p) => ({ ...p, [h.ticker]: v }))} aria-label={`${h.ticker} price`} />
          </label>
        ))}
      </div>
    </FormDialog>
  )
}

// ------------------------------------------------------------------ cash

function FundDialog({ onClose }: P) {
  const { data, run, toast } = useApp()
  const [amount, setAmount] = useState('')
  const [rate, setRate] = useState(typed(data.settings.fxRate))
  const [fee, setFee] = useState('')
  const [historical, setHistorical] = useState(false)
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  const cost = (isNum(amount) ? n(amount) : 0) * (isNum(rate) ? n(rate) : 0) + (isNum(fee) ? n(fee) : 0)

  return (
    <FormDialog
      open
      onClose={onClose}
      title="Buy dollars"
      subtitle="Move Naira into your USD wallet."
      submitLabel="Fund wallet"
      busy={busy}
      canSubmit={isNum(amount) && n(amount) > 0}
      initialFocus={first}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(() => api.fundUsd({ usd: n(amount), rate: opt(rate), feeNgn: opt(fee), historical }), { rethrowValidation: true })
          if (ok) {
            toast(historical ? 'Past funding logged' : `Added ${usd(n(amount))} to your wallet`)
            onClose()
          }
          return ok
        })
      }
    >
      <Field label="Dollars" error={errors.usd}>
        <AmountInput ref={first} big sign="$" value={amount} onChange={setAmount} placeholder="0" />
      </Field>
      <div className="form-row">
        <Field label="Naira per dollar" error={errors.rate}>
          <AmountInput sign="₦" value={rate} onChange={setRate} />
        </Field>
        <Field label="Fee" error={errors.feeNgn}>
          <AmountInput sign="₦" value={fee} onChange={setFee} placeholder="0" />
        </Field>
      </div>
      <label className="check">
        <input type="checkbox" checked={historical} onChange={(e) => setHistorical(e.target.checked)} />
        <span>This already happened: update my average cost, leave balances alone</span>
      </label>
      <div className="summary">
        <div>
          <span>Naira cost</span>
          <Money className="summary-big">{ngn(cost, true)}</Money>
        </div>
        {!historical && (
          <div className={cost > data.valuation.ngnCash ? 'is-bad' : ''}>
            <span>Naira cash</span>
            <Money>{ngn(data.valuation.ngnCash, true)}</Money>
          </div>
        )}
      </div>
    </FormDialog>
  )
}

function ConvertDialog({ onClose }: P) {
  const { data, run, toast } = useApp()
  const [amount, setAmount] = useState('')
  const [rate, setRate] = useState(typed(data.settings.fxRate))
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  const ngnOut = (isNum(amount) ? n(amount) : 0) * (isNum(rate) ? n(rate) : 0)

  return (
    <FormDialog
      open
      onClose={onClose}
      title="Convert to Naira"
      subtitle={`Wallet balance ${usd(data.valuation.usdCash)}`}
      submitLabel="Convert"
      busy={busy}
      canSubmit={isNum(amount) && n(amount) > 0}
      initialFocus={first}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(() => api.convertUsd({ usd: n(amount), rate: opt(rate) }), { rethrowValidation: true })
          if (ok) {
            toast(`Converted ${usd(n(amount))}`)
            onClose()
          }
          return ok
        })
      }
    >
      <Field label="Dollars" error={errors.usd}>
        <div className="input-with-action">
          <AmountInput ref={first} big sign="$" value={amount} onChange={setAmount} placeholder="0" />
          <button type="button" className="chip-btn" onClick={() => setAmount(typed(data.valuation.usdCash))}>
            Max
          </button>
        </div>
      </Field>
      <Field label="Naira per dollar" error={errors.rate}>
        <AmountInput sign="₦" value={rate} onChange={setRate} />
      </Field>
      <div className="summary">
        <div>
          <span>You receive</span>
          <Money className="summary-big">{ngn(ngnOut, true)}</Money>
        </div>
      </div>
    </FormDialog>
  )
}

function FxDialog({ onClose }: P) {
  const { data, run, toast } = useApp()
  const [rate, setRate] = useState(typed(data.settings.fxRate))
  const [source, setSource] = useState('')
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  return (
    <FormDialog
      open
      onClose={onClose}
      title="Exchange rate"
      subtitle="Used to value dollar assets in Naira."
      submitLabel="Save rate"
      busy={busy}
      canSubmit={isNum(rate)}
      initialFocus={first}
      size="sm"
      onSubmit={() =>
        submit(async () => {
          const ok = await run(() => api.setFx(n(rate), source || undefined), { rethrowValidation: true })
          if (ok) {
            toast('Rate updated')
            onClose()
          }
          return ok
        })
      }
    >
      <Field label="Naira per dollar" error={errors.rate}>
        <AmountInput ref={first} big sign="₦" value={rate} onChange={setRate} />
      </Field>
      <Field label="Source" hint="e.g. parallel market, CBN, bank" error={errors.source}>
        <input className="input" value={source} onChange={(e) => setSource(e.target.value)} maxLength={60} />
      </Field>
    </FormDialog>
  )
}

function BalancesDialog({ onClose }: P) {
  const { data, run, toast } = useApp()
  const v = data.valuation
  const [ngnCash, setNgnCash] = useState(typed(v.ngnCash))
  const [usdCash, setUsdCash] = useState(typed(v.usdCash))
  const [liab, setLiab] = useState(typed(v.liabilities))
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  return (
    <FormDialog
      open
      onClose={onClose}
      title="Cash and debts"
      subtitle="What the app counts as cash in your net worth, and what you owe."
      submitLabel="Save"
      busy={busy}
      canSubmit={isNum(ngnCash) && isNum(usdCash) && isNum(liab)}
      initialFocus={first}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(() => api.balances({ ngnCash: n(ngnCash), usdCash: n(usdCash), liabilities: n(liab) }), { rethrowValidation: true })
          if (ok) {
            toast('Cash and debts saved')
            onClose()
          }
          return ok
        })
      }
    >
      <Field label="Naira cash" error={errors.ngnCash}>
        <AmountInput ref={first} sign="₦" value={ngnCash} onChange={setNgnCash} />
      </Field>
      <Field label="Dollar wallet" error={errors.usdCash}>
        <AmountInput sign="$" value={usdCash} onChange={setUsdCash} />
      </Field>
      <Field label="What you owe" hint="Loans and card balances. Taken off your net worth." error={errors.liabilities}>
        <AmountInput sign="₦" value={liab} onChange={setLiab} />
      </Field>
    </FormDialog>
  )
}

function FeeDialog({ onClose }: P) {
  const { data, run, toast } = useApp()
  const [fee, setFee] = useState(String(+(data.settings.usdFeeRate * 100).toFixed(2)))
  const { busy, errors, submit } = useSubmit()
  return (
    <FormDialog
      open
      onClose={onClose}
      title="US trading fee"
      submitLabel="Save"
      size="sm"
      busy={busy}
      canSubmit={isNum(fee)}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(() => api.settings({ usdFeeRate: n(fee) / 100 }), { rethrowValidation: true })
          if (ok) {
            toast('Fee updated')
            onClose()
          }
          return ok
        })
      }
    >
      <Field label="Fee per trade" hint="Applied to US buys and sells." error={errors.usdFeeRate}>
        <AmountInput sign="%" value={fee} onChange={setFee} />
      </Field>
    </FormDialog>
  )
}

// ------------------------------------------------------------------ budget

export const CATEGORIES: { value: BudgetCategory; label: string; hint: string }[] = [
  { value: 'income', label: 'Income', hint: 'Money in' },
  { value: 'fixed', label: 'Fixed', hint: 'Rent, bills' },
  { value: 'variable', label: 'Variable', hint: 'Food, transport' },
  { value: 'savings', label: 'Savings', hint: 'Emergency fund' },
  { value: 'invest', label: 'Invest', hint: 'Equities, ETFs' },
]

function BudgetDialog({ onClose, line, category }: P & { line?: BudgetLine; category?: BudgetCategory }) {
  const { run, toast } = useApp()
  const [cat, setCat] = useState<BudgetCategory>(line?.category ?? category ?? 'variable')
  const [item, setItem] = useState(line?.item ?? '')
  const [amount, setAmount] = useState(line ? typed(line.amount) : '')
  const [notes, setNotes] = useState(line?.notes ?? '')
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  const body = () => ({ category: cat, item, amount: n(amount), notes })
  return (
    <FormDialog
      open
      onClose={onClose}
      title={line ? 'Edit line' : 'Add budget line'}
      subtitle="Monthly amounts in Naira."
      submitLabel="Save"
      busy={busy}
      canSubmit={item.trim() !== '' && isNum(amount)}
      initialFocus={first}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(() => (line ? api.updateBudget(line.id, body()) : api.addBudget(body())), { rethrowValidation: true })
          if (ok) {
            toast(line ? 'Line updated' : 'Line added')
            onClose()
          }
          return ok
        })
      }
    >
      <Field label="Category" error={errors.category}>
        <Select label="Category" value={cat} onChange={setCat} options={CATEGORIES} />
      </Field>
      <div className="form-row">
        <Field label="Item" error={errors.item}>
          <input ref={first} className="input" value={item} onChange={(e) => setItem(e.target.value)} maxLength={80} placeholder="Rent" />
        </Field>
        {line?.fromBank ? (
          <Field label="Naira this month" hint="This follows the dividends your bank receives.">
            <input className="input" value={isHidden() ? '' : typed(line.amount)} readOnly />
          </Field>
        ) : (
          <Field label="Naira a month" error={errors.amount}>
            <AmountInput sign="₦" value={amount} onChange={setAmount} placeholder="0" />
          </Field>
        )}
      </div>
      <Field label="Notes" error={errors.notes}>
        <input className="input" value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={200} />
      </Field>
    </FormDialog>
  )
}

// ------------------------------------------------------------------ research

function WatchDialog({ onClose, item }: P & { item?: WatchItem }) {
  const { run, toast } = useApp()
  const [f, setF] = useState({
    ticker: item?.ticker ?? '',
    name: item?.name ?? '',
    price: item ? typed(item.price) : '',
    support: item?.support ? typed(item.support) : '',
    resistance: item?.resistance ? typed(item.resistance) : '',
    stance: item?.stance ?? '',
    signals: item?.signals ?? '',
    thesis: item?.thesis ?? '',
    plan: item?.plan ?? '',
    series: item?.series.join(', ') ?? '',
  })
  const amt = (k: 'price' | 'support' | 'resistance') => (v: string) => setF((s) => ({ ...s, [k]: v }))
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF((s) => ({ ...s, [k]: e.target.value }))
  const { busy, errors, submit } = useSubmit()
  const first = useRef<HTMLInputElement>(null)
  const series = useMemo(() => f.series.split(/[\s,;]+/).filter(Boolean).map(parseAmount), [f.series])
  const seriesOk = series.every(Number.isFinite)

  return (
    <FormDialog
      open
      onClose={onClose}
      title={item ? `Edit ${item.ticker}` : 'Add to your watchlist'}
      submitLabel="Save"
      size="lg"
      busy={busy}
      canSubmit={f.ticker.trim() !== '' && isNum(f.price) && seriesOk}
      initialFocus={first}
      onSubmit={() =>
        submit(async () => {
          const ok = await run(
            () =>
              api.upsertWatch(f.ticker.trim(), {
                name: f.name,
                price: n(f.price),
                support: opt(f.support) ?? 0,
                resistance: opt(f.resistance) ?? 0,
                stance: f.stance,
                signals: f.signals,
                thesis: f.thesis,
                plan: f.plan,
                series,
              }),
            { rethrowValidation: true },
          )
          if (ok) {
            toast('Research saved')
            onClose()
          }
          return ok
        })
      }
    >
      <div className="form-row">
        <Field label="Ticker" error={errors.ticker}>
          <TickerInput ref={first} value={f.ticker} onChange={(v) => setF((s) => ({ ...s, ticker: v }))} onPick={(p) => setF((s) => ({ ...s, ticker: p.ticker, name: p.name || s.name, price: typed(p.price) }))} readOnly={!!item} />
        </Field>
        <Field label="Name" error={errors.name}>
          <input className="input" value={f.name} onChange={set('name')} maxLength={80} />
        </Field>
      </div>
      <div className="form-row form-row--3">
        <Field label="Price" error={errors.price}>
          <AmountInput value={f.price} onChange={amt('price')} />
        </Field>
        <Field label="Support" error={errors.support}>
          <AmountInput value={f.support} onChange={amt('support')} />
        </Field>
        <Field label="Resistance" error={errors.resistance}>
          <AmountInput value={f.resistance} onChange={amt('resistance')} />
        </Field>
      </div>
      <div className="form-row">
        <Field label="Stance" hint="e.g. Bull flag, Accumulate" error={errors.stance}>
          <input className="input" value={f.stance} onChange={set('stance')} maxLength={80} />
        </Field>
        <Field label="Price history" hint="Comma-separated, oldest first" error={errors.series ?? (seriesOk ? undefined : 'Numbers only')}>
          <input className="input num" value={f.series} onChange={set('series')} />
        </Field>
      </div>
      <Field label="Signals" hint="Moving averages, volume, pattern" error={errors.signals}>
        <input className="input" value={f.signals} onChange={set('signals')} maxLength={500} />
      </Field>
      <Field label="Thesis" error={errors.thesis}>
        <textarea className="input textarea" rows={3} value={f.thesis} onChange={set('thesis')} maxLength={4000} />
      </Field>
      <Field label="Plan" hint="Entry, stop, target" error={errors.plan}>
        <textarea className="input textarea" rows={2} value={f.plan} onChange={set('plan')} maxLength={500} />
      </Field>
    </FormDialog>
  )
}

function DossierDialog({ onClose, item }: P & { item: WatchItem }) {
  const { data, market, open, run, toast } = useApp()
  const quote = market.quote(item.ticker)
  const show = (v: number) => price(v, quote?.market === 'US' ? 'USD' : 'NGN')
  const old = levelsAreOld(item)
  // The exchange's own closes once there are enough of them. Until then the typed series, as long as it still ends near the price.
  const recorded = quote && quote.history.length >= MIN_HISTORY
  const last = item.series.at(-1)
  const series = recorded ? quote.history : last && Math.abs(last / item.price - 1) < 0.1 ? item.series : []
  return (
    <Dialog
      open
      onClose={onClose}
      size="lg"
      title={item.ticker}
      subtitle={item.name}
      footer={
        <>
          <button
            type="button"
            className="btn btn--ghost btn--danger-text"
            onClick={() =>
              open({
                kind: 'confirm',
                title: `Remove ${item.ticker}?`,
                body: 'It leaves your watchlist, and your levels and notes for it are deleted.',
                confirm: 'Remove',
                onConfirm: async () => {
                  const ok = await run(() => api.removeWatch(item.ticker))
                  if (ok) toast(`${item.ticker} removed from your watchlist`)
                  return ok
                },
              })
            }
          >
            Remove
          </button>
          <span className="spacer" />
          <button type="button" className="btn" onClick={() => open({ kind: 'watch', item })}>
            <Icon name="pencil" size={15} /> Edit
          </button>
          <button type="button" className="btn btn--primary" onClick={() => open({ kind: 'trade', side: 'buy', holding: data.holdings.find((h) => h.ticker === item.ticker), ticker: item.ticker })}>
            Buy
          </button>
        </>
      }
    >
      <div className="dossier">
        <div className="dossier-top">
          <div>
            <div className="label">Price</div>
            <div className="dossier-price num">{show(item.price)}</div>
            <div className="row-actions">
              {quote ? (
                <>
                  <Delta value={quote.changePct} size="sm" />
                  <span className="muted small">{sessionLabel(quote.asOf)}</span>
                </>
              ) : (
                <span className="muted small">Price you typed</span>
              )}
              {item.stance && <span className="pill">{item.stance}</span>}
            </div>
          </div>
          <Sparkline series={series} width={220} height={64} />
        </div>
        {old && (
          <p className="level-note">
            <Icon name="alert" size={16} />
            <span>
              Support {show(item.support)} and resistance {show(item.resistance)} were set for a very different price. Choose Edit to set new ones.
            </span>
          </p>
        )}
        {!old && item.resistance > item.support && (
          <div className="dossier-range">
            <div className="range-labels num">
              <span>Support {show(item.support)}</span>
              <span>{item.rangePct.toFixed(0)}% of range</span>
              <span>Resistance {show(item.resistance)}</span>
            </div>
            <RangeBar support={item.support} resistance={item.resistance} price={item.price} pct={item.rangePct} />
          </div>
        )}
        {item.signals && (
          <section>
            <h3 className="label">Signals</h3>
            <p>{item.signals}</p>
          </section>
        )}
        {item.thesis && (
          <section>
            <h3 className="label">Thesis</h3>
            <p>{item.thesis}</p>
          </section>
        )}
        {item.plan && (
          <section className="dossier-plan">
            <h3 className="label">Plan</h3>
            <p>{item.plan}</p>
          </section>
        )}
      </div>
    </Dialog>
  )
}

// ------------------------------------------------------------------ confirm

function ConfirmDialog({ onClose, title, body, confirm, onConfirm }: P & { title: string; body: string; confirm: string; onConfirm: () => Promise<unknown> | void }) {
  const [busy, setBusy] = useState(false)
  const cancel = useRef<HTMLButtonElement>(null)
  return (
    <Dialog
      open
      onClose={onClose}
      size="sm"
      title={title}
      initialFocus={cancel}
      footer={
        <>
          <button ref={cancel} type="button" className="btn btn--ghost" onClick={onClose}>
            Cancel
          </button>
          <button
            type="button"
            className="btn btn--danger"
            aria-busy={busy}
            onClick={async () => {
              setBusy(true)
              const ok = await onConfirm()
              setBusy(false)
              if (ok !== false) onClose()
            }}
          >
            {confirm}
          </button>
        </>
      }
    >
      <p className="muted">{body}</p>
    </Dialog>
  )
}
