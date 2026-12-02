import { useRef, useState } from 'react'
import { Link } from 'react-router'
import { resendEmailCode, verifyEmail } from '../../../api/auth'
import { Alert } from '../../../components/Alert/Alert'
import { Brand } from '../../../components/Brand/Brand'
import { Button } from '../../../components/Button/Button'
import { StatePanel } from '../../../components/StatePanel/StatePanel'
import { TextField } from '../../../components/TextField/TextField'
import { ThemeSwitch } from '../../../components/ThemeSwitch/ThemeSwitch'
import { texts } from '../../../texts'
import { errorMessage, formFailure } from '../../errorMessage'
import { AuthForm } from '../AuthForm/AuthForm'
import { emailError, validateVerify, type VerifyValues } from '../authValues'
import { forgetVerification, getVerification } from '../session'
import { useAuthForm } from '../useAuthForm'
import styles from './VerifyEmail.module.css'

const copy = texts.auth.verify

/** Kayıttan veya doğrulanmamış girişten sonra açılır; e-posta yalnızca bellekten gelir. */
export function VerifyEmail() {
  const [remembered] = useState(getVerification)
  const [verified, setVerified] = useState(false)
  const [resend, setResend] = useState<{ pending: boolean; tone?: 'info' | 'error'; text?: string }>({
    pending: false,
  })
  const resending = useRef(false)

  async function send({ email, code }: VerifyValues) {
    const result = await verifyEmail(email, code)
    if (result.ok) {
      forgetVerification()
      setVerified(true)
      return undefined
    }
    const { error } = result
    if (error.kind === 'http' && error.code === 'VERIFICATION_CODE_INVALID') {
      return { fields: { code: errorMessage(error) } }
    }
    return formFailure<VerifyValues>(error, {
      email: texts.auth.validation.email,
      code: texts.auth.validation.code,
    })
  }

  const { form } = useAuthForm(
    !verified,
    { email: remembered?.email ?? '', code: '' },
    validateVerify,
    send,
    'code',
  )

  async function requestCode() {
    if (resending.current) return
    if (emailError(form.values.email)) {
      setResend({ pending: false, tone: 'error', text: copy.resendNeedsEmail })
      return
    }
    resending.current = true
    setResend({ pending: true })
    const result = await resendEmailCode(form.values.email)
    resending.current = false
    setResend(
      result.ok
        ? { pending: false, tone: 'info', text: copy.resent }
        : { pending: false, tone: 'error', text: errorMessage(result.error) },
    )
  }

  const { fields } = texts.auth

  return (
    <main className={styles.page}>
      <div className={styles.bar}>
        <Brand />
        <ThemeSwitch />
      </div>
      {verified ? (
        <StatePanel
          icon="check"
          title={copy.waitingTitle}
          action={
            <Link className={styles.link} to="/login">
              {copy.back}
            </Link>
          }
        >
          {copy.waiting}
        </StatePanel>
      ) : (
        <section className={`surface ${styles.card}`} aria-labelledby="verify-title">
          <h1 className={styles.title} id="verify-title">
            {copy.title}
          </h1>
          {remembered && (
            <Alert tone={remembered.notVerified ? 'info' : 'success'}>
              {remembered.notVerified ? copy.notVerified : copy.registered}
            </Alert>
          )}
          <p className={styles.intro}>{copy.intro}</p>
          <AuthForm
            message={form.failure?.message}
            failedAttempts={form.failedAttempts}
            pending={form.pending}
            submitLabel={copy.submit}
            pendingLabel={copy.pending}
            onSubmit={form.onSubmit}
          >
            <TextField
              label={fields.email}
              type="email"
              name="email"
              autoComplete="email"
              maxLength={254}
              value={form.values.email}
              error={form.failure?.fields?.email}
              readOnly={form.pending}
              onChange={(event) => form.onChange('email', event.target.value)}
            />
            <TextField
              label={copy.code}
              name="code"
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              value={form.values.code}
              error={form.failure?.fields?.code}
              readOnly={form.pending}
              onChange={(event) => form.onChange('code', event.target.value.trim())}
            />
          </AuthForm>
          {resend.text && resend.tone && <Alert tone={resend.tone}>{resend.text}</Alert>}
          <div className={styles.actions}>
            <Button
              variant="outline"
              icon="mail"
              pendingLabel={resend.pending && copy.resending}
              onClick={requestCode}
            >
              {copy.resend}
            </Button>
            <Link className={styles.link} to="/login">
              {copy.back}
            </Link>
          </div>
        </section>
      )}
    </main>
  )
}
