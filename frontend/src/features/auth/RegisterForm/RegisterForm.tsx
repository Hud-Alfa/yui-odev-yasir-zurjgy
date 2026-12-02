import { PasswordField } from '../../../components/PasswordField/PasswordField'
import { TextField } from '../../../components/TextField/TextField'
import { texts } from '../../../texts'
import { AuthForm, type AuthFormProps } from '../AuthForm/AuthForm'
import type { RegisterValues } from '../authValues'
import styles from './RegisterForm.module.css'

export function RegisterForm({
  values,
  failure,
  pending,
  onChange,
  ...frame
}: AuthFormProps<RegisterValues>) {
  const { fields, register } = texts.auth

  const bind = (name: keyof RegisterValues) => ({
    name,
    value: values[name],
    error: failure?.fields?.[name],
    readOnly: pending,
    onChange: (event: { target: { value: string } }) => onChange(name, event.target.value),
  })

  return (
    <AuthForm
      {...frame}
      message={failure?.message}
      pending={pending}
      submitLabel={register.submit}
      pendingLabel={register.pending}
      twoColumns
    >
      <div className={styles.names}>
        <TextField {...bind('firstName')} label={fields.firstName} autoComplete="given-name" maxLength={100} />
        <TextField {...bind('lastName')} label={fields.lastName} autoComplete="family-name" maxLength={100} />
      </div>
      <TextField
        {...bind('email')}
        label={fields.email}
        type="email"
        autoComplete="email"
        maxLength={254}
      />
      {/* maxLength yok: yapıştırılan uzun parola sessizce kısalırdı. */}
      <PasswordField
        {...bind('password')}
        label={fields.password}
        hint={fields.passwordHint}
        autoComplete="new-password"
      />
      <TextField
        {...bind('phone')}
        label={fields.phone}
        hint={fields.phoneHint}
        type="tel"
        autoComplete="tel"
        required={false}
      />
    </AuthForm>
  )
}
