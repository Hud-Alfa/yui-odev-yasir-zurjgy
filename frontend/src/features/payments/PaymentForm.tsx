import { type FormEvent, useId, useState } from 'react'
import type { Account } from '../../api/accounts'
import type { PaymentKind } from '../../api/payments'
import { Alert } from '../../components/Alert/Alert'
import { formatAmount } from '../../components/Amount/formatAmount'
import { Button } from '../../components/Button/Button'
import { SelectField } from '../../components/SelectField/SelectField'
import { TextField } from '../../components/TextField/TextField'
import { texts } from '../../texts'
import styles from './Payments.module.css'

const copy = texts.payments

export interface FormValues {
  accountId: string
  destination: string
  amount: string
  description: string
}

export type FormErrors = Partial<Record<keyof FormValues, string>>

interface PaymentFormProps {
  kind: PaymentKind
  accounts: Account[]
  values: FormValues
  errors: FormErrors
  message?: string
  pending: boolean
  onChange: (values: FormValues) => void
  onSubmit: () => void
}

export function PaymentForm({ kind, accounts, values, errors, message, pending, onChange, onSubmit }: PaymentFormProps) {
  const set = (name: keyof FormValues) => (event: { target: { value: string } }) =>
    onChange({ ...values, [name]: event.target.value })
  const id = useId()
  // Gönderen hesap alıcı olamaz; diğer aktif hesaplar "Hesaplarım" altında seçilir.
  const own = kind === 'transfer' ? accounts.filter((account) => account.id !== values.accountId) : []
  const [other, setOther] = useState(true)
  const ownMode = own.length > 0 && !other

  function changeSource(event: { target: { value: string } }) {
    const source = accounts.find((account) => account.id === event.target.value)
    // Seçili alıcı yeni gönderen olduysa seçim boşalır; aynı hesaba transfer gösterilmez.
    const clear = ownMode && source?.accountNumber === values.destination
    onChange({ ...values, accountId: event.target.value, destination: clear ? '' : values.destination })
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    onSubmit()
  }

  return (
    <form className={`surface ${styles.form} ${styles.wide}`} noValidate onSubmit={submit}>
      {message && <Alert tone="error">{message}</Alert>}
      <div className={styles.column}>
        <SelectField
          label={copy.fields.account[kind]}
          value={values.accountId}
          error={errors.accountId}
          options={accounts.map((account) => ({
            value: account.id,
            label: copy.accountOption(account.accountNumber, formatAmount(account.balance) ?? account.balance),
          }))}
          onChange={changeSource}
        />
        {own.length > 0 && (
          <fieldset
            className={styles.recipients}
            aria-describedby={ownMode && errors.destination ? `${id}-error` : undefined}
          >
            <legend className={styles.legend}>{copy.fields.recipient}</legend>
            <p className={styles.muted}>
              {copy.fields.ownAccounts}
            </p>
            {own.map((account) => (
              <label key={account.id} className={styles.option}>
                <input
                  type="radio"
                  name={`${id}-recipient`}
                  checked={ownMode && values.destination === account.accountNumber}
                  onChange={() => {
                    setOther(false)
                    onChange({ ...values, destination: account.accountNumber })
                  }}
                />
                <span className={styles.optionText}>
                  {account.accountNumber}
                  <span className={styles.badge}>{copy.fields.own}</span>
                </span>
              </label>
            ))}
            <label className={styles.option}>
              <input
                type="radio"
                name={`${id}-recipient`}
                checked={!ownMode}
                onChange={() => {
                  setOther(true)
                  onChange({ ...values, destination: '' })
                }}
              />
              <span className={styles.optionText}>{copy.fields.otherAccount}</span>
            </label>
            {ownMode && errors.destination && (
              <p className={styles.error} id={`${id}-error`}>
                {errors.destination}
              </p>
            )}
          </fieldset>
        )}
        {kind === 'transfer' && !ownMode && (
          <TextField
            label={copy.fields.destination}
            hint={copy.fields.destinationHint}
            inputMode="numeric"
            autoComplete="off"
            maxLength={12}
            value={values.destination}
            error={errors.destination}
            onChange={set('destination')}
          />
        )}
      </div>
      <div className={styles.column}>
        <TextField
          label={copy.fields.amount}
          hint={copy.fields.amountHint}
          inputMode="decimal"
          autoComplete="off"
          value={values.amount}
          error={errors.amount}
          onChange={set('amount')}
        />
        <TextField
          label={copy.fields.description}
          required={false}
          maxLength={140}
          autoComplete="off"
          value={values.description}
          error={errors.description}
          onChange={set('description')}
        />
        <Button type="submit" pendingLabel={pending && copy.preparing}>
          {copy.prepare}
        </Button>
      </div>
    </form>
  )
}
