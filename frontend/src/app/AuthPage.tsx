import { Navigate, useMatch, useNavigate } from 'react-router'
import { register } from '../api/auth'
import { AuthScreen } from '../features/auth/AuthScreen/AuthScreen'
import type { LoginValues, RegisterValues } from '../features/auth/authValues'
import { forgetVerification, homePath, rememberVerification, signIn } from '../features/auth/session'
import { errorMessage, formFailure } from '../features/errorMessage'
import { setNotice, useSessionState } from '../storage/session'
import { texts } from '../texts'

const messages = texts.auth.validation

/** /login ve /register aynı bileşende kalır; adres değişince ekran yeniden kurulmaz, kayar. */
export function AuthPage() {
  const navigate = useNavigate()
  const mode = useMatch('/register') ? 'register' : 'login'
  const { user, notice } = useSessionState()

  // Başarılı girişte oturum açılır ve bu yönlendirme çalışır.
  if (user) return <Navigate to={homePath(user)} replace />

  async function onLogin({ email, password }: LoginValues) {
    setNotice(null)
    const result = await signIn(email, password)
    if (result.ok) {
      forgetVerification()
      return undefined
    }
    const { error } = result
    if (error.kind === 'http' && error.code === 'EMAIL_NOT_VERIFIED') {
      rememberVerification(email, true)
      navigate('/verify-email')
      return undefined
    }
    return formFailure<LoginValues>(error, { email: messages.email, password: messages.check })
  }

  async function onRegister(values: RegisterValues) {
    const result = await register(values)
    if (result.ok) {
      rememberVerification(values.email, false)
      navigate('/verify-email')
      return undefined
    }
    const { error } = result
    if (error.kind === 'http' && error.code === 'EMAIL_ALREADY_REGISTERED') {
      return { fields: { email: errorMessage(error) } }
    }
    return formFailure<RegisterValues>(error, {
      firstName: messages.check,
      lastName: messages.check,
      email: messages.email,
      password: messages.passwordRules,
      phone: messages.phone,
    })
  }

  return (
    <AuthScreen
      mode={mode}
      onModeChange={(next) => navigate(`/${next}`)}
      onLogin={onLogin}
      onRegister={onRegister}
      notice={notice ? texts.notices[notice] : undefined}
    />
  )
}
