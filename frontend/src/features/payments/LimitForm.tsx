import { type FormEvent, useRef, useState } from 'react'
import { setTransactionLimit } from '../../api/payments'
import { Alert } from '../../components/Alert/Alert'
import { Button } from '../../components/Button/Button'
import { TextField } from '../../components/TextField/TextField'
import type { Session } from '../../storage/session'
import { texts } from '../../texts'
import { errorMessage } from '../errorMessage'
import styles from './Payments.module.css'
import { pinInput } from './pinInput'
import { isDefinite, isPinShape, parseAmount } from './rules'

const copy = texts.settings

/** Kişisel limiti PIN ile değiştirir (endpoint 39). Her sonuçta değerler /me'den yeniden okunur. */
export function LimitForm({ session, onChanged }: { session: Session; onChanged: () => void }) {
  const [amount, setAmount] = useState('')
  const [pin, setPin] = useState('')
  const [errors, setErrors] = useState<{ amount?: string; pin?: string }>({})
  const [notice, setNotice] = useState<{ tone: 'success' | 'error' | 'warning'; text: string }>()
  const [pending, setPending] = useState(false)
  const busy = useRef(false)

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (busy.current) return
    const value = parseAmount(amount)
    const next = {
      amount: value ? undefined : copy.limitInvalid,
      pin: isPinShape(pin) ? undefined : texts.payments.validation.pin,
    }
    setErrors(next)
    if (!value || next.pin) return
    busy.current = true
    setPending(true)
    setNotice(undefined)
    const result = await setTransactionLimit(session, value, pin)
    busy.current = false
    setPending(false)
    setPin('')
    if (result.ok) {
      setAmount('')
      setNotice({ tone: 'success', text: copy.changed })
      onChanged()
      return
    }
    const { error } = result
    if (error.kind === 'aborted') return
    if (error.kind === 'http' && error.code === 'PIN_INCORRECT') {
      setErrors({ pin: texts.payments.remaining(error.remainingAttempts ?? 0) })
    } else if (error.kind === 'http' && error.code === 'VALIDATION_FAILED' && error.fields.includes('amount')) {
      setErrors({ amount: copy.limitInvalid })
    } else if (isDefinite(error)) {
      setNotice({ tone: 'error', text: errorMessage(error) })
      if (error.kind === 'http' && error.code === 'PIN_LOCKED') onChanged()
    } else {
      setNotice({ tone: 'warning', text: `${copy.limitUnknown} ${errorMessage(error)}` })
      onChanged()
    }
  }

  return (
    <form className={styles.form} noValidate onSubmit={(event) => void submit(event)}>
      <h3 className={styles.sectionTitle}>{copy.changeTitle}</h3>
      {notice && <Alert tone={notice.tone}>{notice.text}</Alert>}
      <TextField
        label={copy.newLimit}
        hint={copy.newLimitHint}
        inputMode="decimal"
        autoComplete="off"
        value={amount}
        error={errors.amount}
        onChange={(event) => setAmount(event.target.value)}
      />
      <TextField
        label={texts.payments.fields.pin}
        {...pinInput}
        value={pin}
        error={errors.pin}
        onChange={(event) => setPin(event.target.value)}
      />
      <Button type="submit" pendingLabel={pending && copy.changing}>
        {copy.change}
      </Button>
    </form>
  )
}
