import { type FormEvent, useRef, useState } from 'react'
import { requestPinCode, setPin } from '../../api/payments'
import { Alert } from '../../components/Alert/Alert'
import { Button } from '../../components/Button/Button'
import { PasswordField } from '../../components/PasswordField/PasswordField'
import { TextField } from '../../components/TextField/TextField'
import type { Session } from '../../storage/session'
import { texts } from '../../texts'
import { errorMessage } from '../errorMessage'
import styles from './Payments.module.css'
import { pinInput } from './pinInput'
import { isPinAllowed } from './rules'

const copy = texts.pin

interface Values {
  password: string
  code: string
  pin: string
  pinAgain: string
}
const empty: Values = { password: '', code: '', pin: '', pinAgain: '' }
type Errors = Partial<Record<keyof Values, string>>

/** Parola + e-posta koduyla PIN'i ilk kez veya kilitliyken yeniden kurar. Değerler yalnızca bu bileşenin state'inde durur. */
export function PinSetup({ session, locked, onDone }: { session: Session; locked: boolean; onDone: () => void }) {
  const [values, setValues] = useState(empty)
  const [step, setStep] = useState<'password' | 'code'>('password')
  const [errors, setErrors] = useState<Errors>({})
  const [message, setMessage] = useState<string>()
  const [pending, setPending] = useState(false)
  const busy = useRef(false)

  const field = (name: keyof Values) => ({
    value: values[name],
    error: errors[name],
    onChange: (event: { target: { value: string } }) => setValues({ ...values, [name]: event.target.value }),
  })

  async function run(action: () => Promise<void>) {
    if (busy.current) return
    busy.current = true
    setPending(true)
    setMessage(undefined)
    await action()
    busy.current = false
    setPending(false)
  }

  function askCode(event: FormEvent) {
    event.preventDefault()
    if (!values.password) return setErrors({ password: copy.validation.password })
    setErrors({})
    void run(async () => {
      const result = await requestPinCode(session, values.password)
      if (result.ok) setStep('code')
      else if (result.error.kind === 'http' && result.error.code === 'PASSWORD_INCORRECT')
        setErrors({ password: errorMessage(result.error) })
      else if (result.error.kind !== 'aborted') setMessage(errorMessage(result.error))
    })
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    const next: Errors = {}
    if (!/^\d{6}$/.test(values.code)) next.code = copy.validation.code
    if (!isPinAllowed(values.pin)) next.pin = copy.validation.pin
    else if (values.pin !== values.pinAgain) next.pinAgain = copy.validation.pinAgain
    setErrors(next)
    if (Object.keys(next).length > 0) return
    void run(async () => {
      const result = await setPin(session, values.password, values.code, values.pin)
      if (result.ok) {
        // PIN ve parola işi biter bitmez bellekten de silinir.
        setValues(empty)
        onDone()
        return
      }
      const { error } = result
      if (error.kind === 'aborted') return
      // Başarısız denemeden sonra PIN ekranda ve bellekte kalmaz.
      setValues((current) => ({ ...current, pin: '', pinAgain: '' }))
      if (error.kind === 'http' && error.code === 'VERIFICATION_CODE_INVALID') setErrors({ code: errorMessage(error) })
      else if (error.kind === 'http' && error.code === 'VALIDATION_FAILED' && error.fields.includes('pin'))
        setErrors({ pin: copy.validation.pin })
      else if (error.kind === 'http' && error.code === 'PASSWORD_INCORRECT') {
        setValues(empty)
        setStep('password')
        setErrors({ password: errorMessage(error) })
      } else setMessage(errorMessage(error))
    })
  }

  return (
    <section className={`surface ${styles.panel}`} aria-labelledby="pin-setup-title">
      <h2 className={styles.sectionTitle} id="pin-setup-title">
        {locked ? copy.lockedTitle : copy.title}
      </h2>
      <p className={styles.muted}>{locked ? copy.locked : copy.intro}</p>
      {message && <Alert tone="error">{message}</Alert>}
      {step === 'password' ? (
        <form className={styles.form} noValidate onSubmit={askCode}>
          <PasswordField label={copy.password} autoComplete="current-password" {...field('password')} />
          <Button type="submit" pendingLabel={pending && copy.requesting}>
            {copy.requestCode}
          </Button>
        </form>
      ) : (
        <form className={styles.form} noValidate onSubmit={submit}>
          <Alert tone="info">{copy.codeSent}</Alert>
          <TextField
            label={copy.code}
            inputMode="numeric"
            autoComplete="one-time-code"
            maxLength={6}
            {...field('code')}
          />
          <TextField label={copy.pin} hint={copy.pinHint} {...pinInput} {...field('pin')} />
          <TextField label={copy.pinAgain} {...pinInput} {...field('pinAgain')} />
          <Button type="submit" pendingLabel={pending && copy.submitting}>
            {copy.submit}
          </Button>
        </form>
      )}
    </section>
  )
}
