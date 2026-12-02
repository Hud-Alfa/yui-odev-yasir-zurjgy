import type { ReactNode } from 'react'
import { Icon, type IconName } from '../Icon/Icon'
import styles from './StatePanel.module.css'

interface StatePanelProps {
  icon: IconName
  title: string
  /** Hata, ekran okuyucuya hemen bildirilir. */
  isError?: boolean
  action?: ReactNode
  children: ReactNode
}

/** İçeriğin yerine geçen boş ve hata durumları. */
export function StatePanel({ icon, title, isError = false, action, children }: StatePanelProps) {
  return (
    <div className={`surface ${styles.panel}`} role={isError ? 'alert' : undefined}>
      <span className={isError ? styles.error : styles.icon}>
        <Icon name={icon} />
      </span>
      <div className={styles.text}>
        <h2 className={styles.title}>{title}</h2>
        <p className={styles.message}>{children}</p>
      </div>
      {action}
    </div>
  )
}
