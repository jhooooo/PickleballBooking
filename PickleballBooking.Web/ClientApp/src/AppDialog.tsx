import { useLayoutEffect, useRef, type ReactNode } from 'react'

type AppDialogProps = {
  eyebrow: string
  title: string
  cancelText: string
  confirmText: string
  onCancel: () => void
  onConfirm: () => void
  children: ReactNode
}

export default function AppDialog({ eyebrow, title, cancelText, confirmText, onCancel, onConfirm, children }: AppDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null)

  // Closing before React removes the dialog returns focus to the button that opened it.
  useLayoutEffect(() => {
    const dialog = dialogRef.current!
    dialog.showModal()
    return () => dialog.close()
  }, [])

  return (
    <dialog ref={dialogRef} className="app-dialog" aria-labelledby="dialog-title" aria-describedby="dialog-text"
      onCancel={event => { event.preventDefault(); onCancel() }}>
      <p className="eyebrow">{eyebrow}</p>
      <h2 id="dialog-title">{title}</h2>
      <div id="dialog-text">{children}</div>
      <div className="app-dialog-actions">
        <button type="button" className="secondary-button" onClick={onCancel}>{cancelText}</button>
        <button type="button" className="primary-button" onClick={onConfirm}>{confirmText}</button>
      </div>
    </dialog>
  )
}
