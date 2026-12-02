import { texts } from '../../texts'

export interface LoginValues {
  email: string
  password: string
}

export interface RegisterValues extends LoginValues {
  firstName: string
  lastName: string
  /** Boşsa istekte gönderilmez. */
  phone: string
}

export interface VerifyValues {
  email: string
  code: string
}

export type FieldErrors<Values> = { [Name in keyof Values]?: string }

/** Gönderim başarısız olduğunda formda gösterilenler. */
export interface FormFailure<Values> {
  message?: string
  fields?: FieldErrors<Values>
}

export const emptyLogin: LoginValues = { email: '', password: '' }
export const emptyRegister: RegisterValues = {
  firstName: '',
  lastName: '',
  email: '',
  password: '',
  phone: '',
}

const messages = texts.auth.validation

// Kurallar RegisterRequest, CustomerProfileInput ve Identity ayarlarıyla aynı; son sözü API söyler.
const emailPattern = /^[A-Za-z0-9_%+'-]+(\.[A-Za-z0-9_%+'-]+)*@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$/
export const phonePattern = /^\+[1-9][0-9]{7,14}$/

/** Kayıttaki e-posta kuralı; boş da geçersiz sayılır. */
export function emailError(email: string): string | undefined {
  if (!email.trim()) return messages.emailRequired
  return emailPattern.test(email) ? undefined : messages.email
}

export function validateVerify({ email, code }: VerifyValues): FieldErrors<VerifyValues> {
  const errors: FieldErrors<VerifyValues> = {}
  const emailProblem = emailError(email)
  if (emailProblem) errors.email = emailProblem
  if (!code) errors.code = messages.codeRequired
  else if (!/^[0-9]{6}$/.test(code)) errors.code = messages.code
  return errors
}

export function validateLogin({ email, password }: LoginValues): FieldErrors<LoginValues> {
  const errors: FieldErrors<LoginValues> = {}
  if (!email.trim()) errors.email = messages.emailRequired
  if (!password) errors.password = messages.passwordRequired
  return errors
}

export function validateRegister(values: RegisterValues): FieldErrors<RegisterValues> {
  const errors: FieldErrors<RegisterValues> = validateLogin(values)
  if (!values.firstName.trim()) errors.firstName = messages.firstName
  if (!values.lastName.trim()) errors.lastName = messages.lastName
  const emailProblem = emailError(values.email)
  if (emailProblem) errors.email = emailProblem
  if (!errors.password) {
    const { password } = values
    // .NET gibi UTF-16 birimi sayar; [...password] emojiyi tek sayardı.
    if (password.length < 12 || password.length > 128) errors.password = messages.passwordLength
    else if (new Set(password.split('')).size < 5) errors.password = messages.passwordVariety
  }
  if (values.phone && !phonePattern.test(values.phone)) errors.phone = messages.phone
  return errors
}
