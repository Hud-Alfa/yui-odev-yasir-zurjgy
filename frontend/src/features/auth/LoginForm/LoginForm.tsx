import { PasswordField } from '../../../components/PasswordField/PasswordField'
import { TextField } from '../../../components/TextField/TextField'
import { texts } from '../../../texts'
import { AuthForm, type AuthFormProps } from '../AuthForm/AuthForm'
import type { LoginValues } from '../authValues'

interface LoginFormProps extends AuthFormProps<LoginValues> {
  notice?: string
}

export function LoginForm({ values, failure, pending, onChange, ...frame }: LoginFormProps) {
  const { fields, login } = texts.auth

  return (
    <AuthForm
      {...frame}
      message={failure?.message}
      pending={pending}
      submitLabel={login.submit}
      pendingLabel={login.pending}
    >
      <TextField
        label={fields.email}
        type="email"
        name="email"
        autoComplete="username"
        maxLength={256}
        value={values.email}
        error={failure?.fields?.email}
        readOnly={pending}
        onChange={(event) => onChange('email', event.target.value)}
      />
      <PasswordField
        label={fields.password}
        name="password"
        autoComplete="current-password"
        value={values.password}
        error={failure?.fields?.password}
        readOnly={pending}
        onChange={(event) => onChange('password', event.target.value)}
      />
    </AuthForm>
  )
}
