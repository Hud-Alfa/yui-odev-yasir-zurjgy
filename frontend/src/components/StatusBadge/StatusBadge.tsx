import { texts } from '../../texts'
import { Icon, type IconName } from '../Icon/Icon'
import styles from './StatusBadge.module.css'

export type AccountStatus = 'Active' | 'Passive' | 'Closed'

const icons: Record<AccountStatus, IconName> = {
  Active: 'check',
  Passive: 'pause',
  Closed: 'lock',
}

export function StatusBadge({ status }: { status: AccountStatus }) {
  return (
    <span className={styles.badge}>
      <Icon name={icons[status]} />
      {texts.accounts.status[status]}
    </span>
  )
}
