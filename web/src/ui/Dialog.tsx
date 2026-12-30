import { useEffect, useId, useRef, useState, type FormEvent, type ReactNode, type RefObject } from 'react'
import Icon from './Icon'
import { useLeaving } from './motion'
import { byTouch, useAboveKeyboard, useSwipeAway } from './touch'

interface DialogProps {
  open: boolean
  onClose: () => void
  title: string
  subtitle?: string
  children: ReactNode
  footer?: ReactNode
  size?: 'sm' | 'md' | 'lg' | 'pane'
  initialFocus?: RefObject<HTMLElement | null>
}

/**
 * Native <dialog>: the browser provides the top layer, inert background, focus trap, Esc and focus
 * restoration. Renders as a bottom sheet on phones (CSS), a centred glass panel elsewhere.
 * Swiping it down or pressing beside it closes it, unless you have typed something: then it asks first.
 */
export default function Dialog({ open, onClose, title, subtitle, children, footer, size = 'md', initialFocus }: DialogProps) {
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  // On the way out it is closed for the browser at once, but keeps its content until it has faded.
  const live = !useLeaving() && open

  useEffect(() => {
    const el = ref.current
    if (!el) return
    if (live && !el.open) {
      el.showModal()
      if (!byTouch()) initialFocus?.current?.focus()
    } else if (!live && el.open) {
      el.close()
    }
  }, [live, initialFocus])

  const typed = useRef(false)
  const [asking, setAsking] = useState(false)
  const keep = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    if (asking) keep.current?.focus()
  }, [asking])
  /** Closes, or asks first. Says which. */
  const away = () => {
    if (typed.current) setAsking(true)
    else onClose()
    return !typed.current
  }
  const swipe = useSwipeAway(ref, away)
  useAboveKeyboard(ref, live)

  return (
    <dialog
      ref={ref}
      onInput={() => {
        typed.current = true
      }}
      className={`dialog dialog--${size}`}
      aria-labelledby={titleId}
      onCancel={(e) => {
        e.preventDefault()
        onClose()
      }}
      onClick={(e) => {
        if (e.target === ref.current) away()
      }}
    >
      {open && (
        <div className="dialog-inner">
          <header className="dialog-head" {...swipe}>
            <div>
              <h2 id={titleId} className="dialog-title">
                {title}
              </h2>
              {subtitle && <p className="dialog-sub">{subtitle}</p>}
            </div>
            <button type="button" className="icon-btn" onClick={onClose} aria-label="Close">
              <Icon name="close" size={16} />
            </button>
          </header>
          <div className="dialog-body">{children}</div>
          {asking ? (
            <footer className="dialog-foot dialog-ask" role="alertdialog" aria-label="Discard what you typed?">
              <span>Discard what you typed?</span>
              <button ref={keep} type="button" className="btn" onClick={() => setAsking(false)}>
                Keep editing
              </button>
              <button type="button" className="btn btn--danger" onClick={onClose}>
                Discard
              </button>
            </footer>
          ) : (
            footer && <footer className="dialog-foot">{footer}</footer>
          )}
        </div>
      )}
    </dialog>
  )
}

/** A dialog whose body is a form; Enter submits, the primary button shows a spinner while busy. */
export function FormDialog({
  open,
  onClose,
  title,
  subtitle,
  submitLabel,
  busy,
  danger,
  canSubmit = true,
  onSubmit,
  children,
  size,
  initialFocus,
}: Omit<DialogProps, 'footer'> & {
  submitLabel: string
  busy: boolean
  danger?: boolean
  canSubmit?: boolean
  onSubmit: () => void
}) {
  const formId = useId()
  return (
    <Dialog
      open={open}
      onClose={onClose}
      title={title}
      subtitle={subtitle}
      size={size}
      initialFocus={initialFocus}
      footer={
        <>
          <button type="button" className="btn btn--ghost" onClick={onClose}>
            Cancel
          </button>
          <button
            type="submit"
            form={formId}
            className={`btn ${danger ? 'btn--danger' : 'btn--primary'}`}
            aria-busy={busy}
            disabled={!canSubmit}
          >
            {submitLabel}
          </button>
        </>
      }
    >
      <form
        id={formId}
        className="form"
        noValidate
        onSubmit={(e: FormEvent) => {
          e.preventDefault()
          if (canSubmit && !busy) onSubmit()
        }}
      >
        {children}
      </form>
    </Dialog>
  )
}
