import { type ReactNode, useEffect, useRef } from 'react'
import { Alert } from '../../../components/Alert/Alert'
import { Button } from '../../../components/Button/Button'
import type { FormFailure } from '../authValues'
import styles from './AuthForm.module.css'

/** Giriş ve kayıt formlarının ortak props'ları. */
export interface AuthFormProps<Values> {
  values: Values
  failure?: FormFailure<Values>
  /** Her artışta odak ilk hatalı alana, o yoksa ilk boş alana gider; yazarken gitmez. */
  failedAttempts: number
  pending: boolean
  onChange: (name: keyof Values, value: string) => void
  onSubmit: () => void
}

interface FrameProps {
  message?: string
  notice?: string
  failedAttempts: number
  pending: boolean
  submitLabel: string
  pendingLabel: string
  onSubmit: () => void
  /** Yatay telefonda alanlar iki sütuna dizilir. */
  twoColumns?: boolean
  children: ReactNode
}

export function AuthForm({
  message,
  notice,
  failedAttempts,
  pending,
  submitLabel,
  pendingLabel,
  onSubmit,
  twoColumns = false,
  children,
}: FrameProps) {
  const form = useRef<HTMLFormElement>(null)

  useEffect(() => {
    if (failedAttempts > 0) {
      const invalid = form.current?.querySelector<HTMLElement>('[aria-invalid="true"]')
      // Alan hatası yoksa odak, hata sonrası boşaltılan parola veya kod alanına gider.
      const target = invalid ?? [...(form.current?.querySelectorAll('input') ?? [])].find((field) => !field.value)
      target?.focus()
    }
  }, [failedAttempts])

  return (
    <form
      ref={form}
      className={twoColumns ? `${styles.form} ${styles.twoColumns}` : styles.form}
      noValidate
      onSubmit={(event) => {
        event.preventDefault()
        onSubmit()
      }}
    >
      {notice && <Alert tone="info">{notice}</Alert>}
      {message && <Alert tone="error">{message}</Alert>}
      {children}
      <Button type="submit" variant="accent" pendingLabel={pending && pendingLabel}>
        {submitLabel}
      </Button>
      <p className="visually-hidden" role="status">
        {pending && pendingLabel}
      </p>
    </form>
  )
}
