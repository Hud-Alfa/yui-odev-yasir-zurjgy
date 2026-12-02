import { type FormEvent, useCallback, useRef, useState } from 'react'
import { getProfile, type Profile, type ProfileValues, updateProfile } from '../../api/customers'
import { useResource } from '../../app/useResource'
import { Alert } from '../../components/Alert/Alert'
import { Button } from '../../components/Button/Button'
import { TextField } from '../../components/TextField/TextField'
import type { Session } from '../../storage/session'
import { texts } from '../../texts'
import { type FieldErrors, phonePattern } from '../auth/authValues'
import { errorMessage, formFailure } from '../errorMessage'
import styles from '../payments/Payments.module.css'

const copy = texts.settings
const fields = texts.auth.fields
const messages = texts.auth.validation

type Notice = { tone: 'success' | 'error' | 'warning'; text: string }

function validate(values: ProfileValues): FieldErrors<ProfileValues> {
  const errors: FieldErrors<ProfileValues> = {}
  if (!values.firstName) errors.firstName = messages.firstName
  if (!values.lastName) errors.lastName = messages.lastName
  if (values.phone && !phonePattern.test(values.phone)) errors.phone = messages.phone
  return errors
}

function ProfileForm({ session, customerId, profile, notice, onSaved, onConflict }: {
  session: Session
  customerId: string
  profile: Profile
  notice?: Notice
  onSaved: (profile: Profile) => void
  onConflict: () => void
}) {
  const [values, setValues] = useState({ ...profile, phone: profile.phone ?? '' })
  const [errors, setErrors] = useState<FieldErrors<ProfileValues>>({})
  const [failure, setFailure] = useState<string>()
  const [pending, setPending] = useState(false)
  const busy = useRef(false)

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (busy.current) return
    const trimmed: ProfileValues = {
      firstName: values.firstName.trim(),
      lastName: values.lastName.trim(),
      phone: values.phone.trim() || null,
    }
    const found = validate(trimmed)
    setErrors(found)
    setFailure(undefined)
    if (Object.keys(found).length > 0) return
    busy.current = true
    setPending(true)
    const result = await updateProfile(session, customerId, trimmed, profile.version)
    busy.current = false
    setPending(false)
    if (result.ok) return onSaved(result.data)
    const { error } = result
    if (error.kind === 'aborted') return
    if (error.kind === 'http' && error.code === 'CONCURRENCY_CONFLICT') return onConflict()
    const { fields: fieldErrors, message } = formFailure<ProfileValues>(error, {
      firstName: messages.check,
      lastName: messages.check,
      phone: messages.phone,
    })
    if (fieldErrors) setErrors(fieldErrors)
    setFailure(message)
  }

  const field = (name: keyof ProfileValues) => ({
    value: values[name],
    error: errors[name],
    onChange: (event: { target: { value: string } }) =>
      setValues((current) => ({ ...current, [name]: event.target.value })),
  })

  return (
    <form className={styles.form} noValidate onSubmit={(event) => void submit(event)}>
      {notice && <Alert tone={notice.tone}>{notice.text}</Alert>}
      {failure && <Alert tone="error">{failure}</Alert>}
      <TextField label={fields.firstName} autoComplete="given-name" maxLength={100} {...field('firstName')} />
      <TextField label={fields.lastName} autoComplete="family-name" maxLength={100} {...field('lastName')} />
      <TextField
        label={fields.phone}
        hint={fields.phoneHint}
        type="tel"
        autoComplete="tel"
        required={false}
        maxLength={16}
        {...field('phone')}
      />
      <p className={styles.muted}>{copy.profileNote}</p>
      <div>
        <Button type="submit" pendingLabel={pending && copy.savingProfile}>
          {copy.saveProfile}
        </Button>
      </div>
    </form>
  )
}

/** Müşterinin kendi adı ve telefonu (endpoint 10-11). */
export function ProfileSection({ session, customerId }: { session: Session; customerId: string }) {
  const load = useCallback((signal: AbortSignal) => getProfile(session, customerId, signal), [session, customerId])
  const [profile, reload] = useResource(load)
  const [saved, setSaved] = useState<Profile | null>(null)
  const [notice, setNotice] = useState<Notice>()
  const current = saved ?? (profile.kind === 'ready' ? profile.data : null)

  return (
    <section className={`surface ${styles.panel}`} aria-labelledby="profile-title">
      <h2 className={styles.sectionTitle} id="profile-title">
        {copy.profileTitle}
      </h2>
      {profile.kind === 'loading' && !current && (
        <p className={styles.muted} role="status">
          {copy.profileLoading}
        </p>
      )}
      {profile.kind === 'error' && (
        <>
          <Alert tone="error">
            <strong>{copy.profileError}</strong> {errorMessage(profile.error)}
          </Alert>
          <div>
            <Button onClick={reload}>{texts.common.retry}</Button>
          </div>
        </>
      )}
      {current && profile.kind !== 'error' && (
        // key: kaydedilen ya da yeniden okunan sürüm formu sunucudaki değerlerle yeniden kurar.
        <ProfileForm
          key={current.version}
          session={session}
          customerId={customerId}
          profile={current}
          notice={notice}
          onSaved={(next) => {
            setSaved(next)
            setNotice({ tone: 'success', text: copy.profileSaved })
          }}
          onConflict={() => {
            setSaved(null)
            setNotice({ tone: 'warning', text: copy.profileConflict })
            reload()
          }}
        />
      )}
    </section>
  )
}
