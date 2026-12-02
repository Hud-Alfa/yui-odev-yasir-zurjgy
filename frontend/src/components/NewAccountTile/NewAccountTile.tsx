import { useEffect, useRef } from 'react'
import { texts } from '../../texts'
import { Alert } from '../Alert/Alert'
import { Button } from '../Button/Button'
import { Icon } from '../Icon/Icon'
import styles from './NewAccountTile.module.css'

export interface NewAccountTileProps {
  step: 'idle' | 'confirm' | 'pending'
  error?: string
  onStart: () => void
  onCancel: () => void
  onConfirm: () => void
}

export function NewAccountTile({ step, error, onStart, onCancel, onConfirm }: NewAccountTileProps) {
  const copy = texts.accounts.create
  const open = step !== 'idle'
  const tile = useRef<HTMLDivElement>(null)
  const wasOpen = useRef(open)

  // Basılan düğme ekrandan kalkıyor; odak sayfanın başına düşmesin.
  useEffect(() => {
    if (wasOpen.current !== open) {
      wasOpen.current = open
      tile.current?.querySelector('button')?.focus()
    }
  }, [open])

  return (
    <div className={styles.tile} ref={tile}>
      {open ? (
        <div className={styles.confirm} role="group" aria-label={copy.question}>
          <div>
            <p className={styles.question}>{copy.question}</p>
            <p className={styles.detail}>{copy.detail}</p>
          </div>
          {error && <Alert tone="error">{error}</Alert>}
          <div className={styles.actions}>
            <Button pendingLabel={step === 'pending' && copy.pending} onClick={onConfirm}>
              {copy.confirm}
            </Button>
            <Button variant="outline" disabled={step === 'pending'} onClick={onCancel}>
              {texts.common.cancel}
            </Button>
          </div>
        </div>
      ) : (
        <button type="button" className={styles.start} onClick={onStart}>
          <Icon name="plus" />
          {copy.action}
        </button>
      )}
      <p className="visually-hidden" role="status">
        {step === 'pending' && copy.pending}
      </p>
    </div>
  )
}
