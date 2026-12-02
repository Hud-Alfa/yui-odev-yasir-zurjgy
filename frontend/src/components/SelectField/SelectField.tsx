import { type ComponentProps, useId } from 'react'
import { Icon } from '../Icon/Icon'
import styles from './SelectField.module.css'

interface SelectFieldProps extends Omit<ComponentProps<'select'>, 'className' | 'id' | 'children'> {
  label: string
  options: readonly { value: string; label: string }[]
  error?: string
}

/** TextField ile aynı görünüm; yerel select klavye ve ekran okuyucu desteğini olduğu gibi verir. */
export function SelectField({ label, options, error, ...select }: SelectFieldProps) {
  const id = useId()
  const errorId = `${id}-error`

  return (
    <div className={styles.field}>
      <label className={styles.label} htmlFor={id}>
        {label}
      </label>
      <div className={styles.control}>
        <select
          {...select}
          id={id}
          className={styles.select}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
        >
          {options.map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
        <span className={styles.chevron}>
          <Icon name="chevronDown" />
        </span>
      </div>
      {error && (
        <p className={styles.error} id={errorId}>
          <Icon name="error" />
          {error}
        </p>
      )}
    </div>
  )
}
