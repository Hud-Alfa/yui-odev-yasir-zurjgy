import type { ComponentProps, MouseEvent } from 'react'
import { Icon, type IconName } from '../Icon/Icon'
import styles from './Button.module.css'

interface ButtonProps extends Omit<ComponentProps<'button'>, 'className'> {
  /** accent: ekran başına en fazla bir ana aksiyon. outline: rengini bulunduğu yüzeyden alır. */
  variant?: 'primary' | 'accent' | 'outline'
  icon?: IconName
  /** Dolu olduğu sürece düğme bu metni gösterir ve basılamaz. */
  pendingLabel?: string | false
}

export function Button({
  variant = 'primary',
  type = 'button',
  icon,
  pendingLabel,
  onClick,
  children,
  ...rest
}: ButtonProps) {
  const pending = Boolean(pendingLabel)

  function handleClick(event: MouseEvent<HTMLButtonElement>) {
    if (pending) {
      event.preventDefault()
    } else {
      onClick?.(event)
    }
  }

  // disabled odağı düşürür, aria-disabled korur. preventDefault, Enter ile gelen gönderimi de durdurur.
  return (
    <button
      {...rest}
      type={type}
      className={`${styles.button} ${styles[variant]}`}
      aria-disabled={pending || undefined}
      onClick={handleClick}
    >
      {icon && <Icon name={icon} />}
      <span className={styles.label}>{pendingLabel || children}</span>
    </button>
  )
}
