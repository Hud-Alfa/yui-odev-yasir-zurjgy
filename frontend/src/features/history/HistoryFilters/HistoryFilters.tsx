import { type FormEvent, useState } from 'react'
import { sorts, transactionTypes } from '../../../api/transactions'
import { Button } from '../../../components/Button/Button'
import { SelectField } from '../../../components/SelectField/SelectField'
import { TextField } from '../../../components/TextField/TextField'
import { texts } from '../../../texts'
import type { FieldErrors } from '../../auth/authValues'
import { emptyFilters, type FilterValues } from '../filters'
import styles from './HistoryFilters.module.css'

const copy = texts.history.filters

const typeOptions = [
  { value: '', label: copy.anyType },
  ...transactionTypes.map((type) => ({ value: type, label: texts.history.types[type] })),
]
const sortOptions = sorts.map((sort) => ({ value: sort, label: copy.sorts[sort] }))

interface HistoryFiltersProps {
  errors: FieldErrors<FilterValues>
  onApply: (values: FilterValues) => void
}

export function HistoryFilters({ errors, onApply }: HistoryFiltersProps) {
  const [values, setValues] = useState(emptyFilters)
  const field = <Name extends keyof FilterValues>(name: Name) => ({
    value: values[name],
    error: errors[name],
    onChange: (event: { target: { value: string } }) =>
      setValues((current) => ({ ...current, [name]: event.target.value })),
  })

  function submit(event: FormEvent) {
    event.preventDefault()
    onApply(values)
  }

  return (
    <form className={styles.form} aria-label={copy.title} noValidate onSubmit={submit}>
      <div className={styles.fields}>
        <TextField label={copy.from} type="date" required={false} hint={copy.dayHint} {...field('from')} />
        <TextField label={copy.to} type="date" required={false} {...field('to')} />
        <SelectField label={copy.type} options={typeOptions} {...field('type')} />
        <TextField
          label={copy.minAmount}
          inputMode="decimal"
          autoComplete="off"
          required={false}
          hint={copy.amountHint}
          {...field('minAmount')}
        />
        <TextField label={copy.maxAmount} inputMode="decimal" autoComplete="off" required={false} {...field('maxAmount')} />
        <SelectField label={copy.sort} options={sortOptions} {...field('sort')} />
      </div>
      <div className={styles.actions}>
        <Button type="submit" icon="check">
          {copy.apply}
        </Button>
        <Button
          variant="outline"
          onClick={() => {
            setValues(emptyFilters)
            onApply(emptyFilters)
          }}
        >
          {copy.clear}
        </Button>
      </div>
    </form>
  )
}
