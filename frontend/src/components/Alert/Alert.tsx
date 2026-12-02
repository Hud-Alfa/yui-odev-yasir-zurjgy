import type { ReactNode } from 'react'
import { Icon, type IconName } from '../Icon/Icon'
import styles from './Alert.module.css'

const icons = {
  error: 'error',
  warning: 'warning',
  success: 'check',
  info: 'info',
} satisfies Record<string, IconName>

interface AlertProps {
  tone: keyof typeof icons
  children: ReactNode
}

export function Alert({ tone, children }: AlertProps) {
  return (
    <div className={`${styles.alert} ${styles[tone]}`} role={tone === 'error' ? 'alert' : 'status'}>
      <Icon name={icons[tone]} />
      <div className={styles.content}>{children}</div>
    </div>
  )
}
