import type { FormEvent } from 'react'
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

  function submit(event: FormEvent) {
    event.preventDefault()
    onSubmit()
  }

  return (
    <form className={`surface ${styles.form}`} noValidate onSubmit={submit}>
      {message && <Alert tone="error">{message}</Alert>}
      <SelectField
        label={copy.fields.account[kind]}
        value={values.accountId}
        error={errors.accountId}
        options={accounts.map((account) => ({
          value: account.id,
          label: copy.accountOption(account.accountNumber, formatAmount(account.balance) ?? account.balance),
        }))}
        onChange={set('accountId')}
      />
      {kind === 'transfer' && (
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
    </form>
  )
}
