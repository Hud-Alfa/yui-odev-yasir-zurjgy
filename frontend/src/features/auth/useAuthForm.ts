import { useRef, useState } from 'react'
import type { FieldErrors, FormFailure } from './authValues'

/**
 * Kapalı form (active false) gönderilmez. send başarıda undefined döndürür, hatayı fırlatmaz.
 * secret (parola veya kod) geçişte ve her gönderim sonucundan sonra silinir.
 */
export function useAuthForm<Values extends { [Name in keyof Values]: string }>(
  active: boolean,
  initial: Values,
  validate: (values: Values) => FieldErrors<Values>,
  send: (values: Values) => Promise<FormFailure<Values> | undefined>,
  secret: keyof Values,
) {
  const [values, setValues] = useState(initial)
  const [failure, setFailure] = useState<FormFailure<Values>>()
  const [failedAttempts, setFailedAttempts] = useState(0)
  const [pending, setPending] = useState(false)
  // Aynı anda gelen ikinci gönderim, pending daha ekrana yansımadan yakalanır.
  const sending = useRef(false)

  function fail(next: FormFailure<Values>) {
    setFailure(next)
    setFailedAttempts((count) => count + 1)
  }

  function change(name: keyof Values, value: string) {
    setValues((current) => ({ ...current, [name]: value }))
    setFailure((current) => current && { ...current, fields: { ...current.fields, [name]: undefined } })
  }

  function clearSecrets() {
    setValues((current) => ({ ...current, [secret]: '' }))
    setFailure(undefined)
  }

  async function submit() {
    // inert tek başına yetmez: parola yöneticisi formu koddan gönderebilir.
    if (!active || sending.current) return
    const fields = validate(values)
    if (Object.keys(fields).length > 0) {
      fail({ fields })
      return
    }

    sending.current = true
    setPending(true)
    setFailure(undefined)
    try {
      const result = await send(values)
      // Başarısız deneme de bitmiş sayılır; gizli alan state'te kalmaz.
      clearSecrets()
      if (result) fail(result)
    } finally {
      sending.current = false
      setPending(false)
    }
  }

  return { form: { values, failure, failedAttempts, pending, onChange: change, onSubmit: submit }, clearSecrets }
}
