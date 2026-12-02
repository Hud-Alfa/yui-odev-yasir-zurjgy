import { useEffect, useState } from 'react'
import { useBlocker } from 'react-router'
import { AuthLayout, type AuthMode } from '../../../components/AuthLayout/AuthLayout'
import {
  emptyLogin,
  emptyRegister,
  type FormFailure,
  type LoginValues,
  type RegisterValues,
  validateLogin,
  validateRegister,
} from '../authValues'
import { LoginForm } from '../LoginForm/LoginForm'
import { RegisterForm } from '../RegisterForm/RegisterForm'
import { useAuthForm } from '../useAuthForm'

interface AuthScreenProps {
  mode: AuthMode
  onModeChange: (mode: AuthMode) => void
  /** Başarıda undefined döndürür, hatayı fırlatmaz. */
  onLogin: (values: LoginValues) => Promise<FormFailure<LoginValues> | undefined>
  onRegister: (values: RegisterValues) => Promise<FormFailure<RegisterValues> | undefined>
  /** Giriş formunun üstündeki bilgi, örneğin oturumun neden kapandığı. */
  notice?: string
}

export function AuthScreen({ mode, onModeChange, onLogin, onRegister, notice }: AuthScreenProps) {
  const login = useAuthForm(mode === 'login', emptyLogin, validateLogin, onLogin, 'password')
  const register = useAuthForm(mode === 'register', emptyRegister, validateRegister, onRegister, 'password')
  const locked = login.form.pending || register.form.pending

  // Geri ve ileri de bir geçiştir; çizimden önce temizlensin diye efekt değil.
  const [shownMode, setShownMode] = useState(mode)
  if (shownMode !== mode) {
    setShownMode(mode)
    login.clearSecrets()
    register.clearSecrets()
  }

  // Yalnızca geri ve ileri durur; başarılı gönderimden sonraki yönlendirme durmaz.
  const blocker = useBlocker(({ historyAction }) => locked && historyAction === 'POP')
  useEffect(() => {
    if (blocker.state === 'blocked') blocker.reset()
  }, [blocker])

  // key, görünür bırakılan parolanın sonraki girişte de görünür yazılmasını önler.
  return (
    <AuthLayout
      mode={mode}
      locked={locked}
      onModeChange={onModeChange}
      login={<LoginForm key={mode} notice={notice} {...login.form} />}
      register={<RegisterForm key={mode} {...register.form} />}
    />
  )
}
