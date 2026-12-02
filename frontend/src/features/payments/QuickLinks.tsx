import { Link } from 'react-router'
import type { PaymentKind } from '../../api/payments'
import { Icon, type IconName } from '../../components/Icon/Icon'
import { texts } from '../../texts'
import { paymentPath } from './paths'
import styles from './Payments.module.css'

const items: { kind: PaymentKind; icon: IconName }[] = [
  { kind: 'transfer', icon: 'arrowOut' },
  { kind: 'deposit', icon: 'arrowIn' },
  { kind: 'withdrawal', icon: 'wallet' },
]

/** Para gönder / Yükle / Çek bağlantıları; hesap verilirse formda seçili gelir. */
export function QuickLinks({ accountId, label }: { accountId?: string; label: string }) {
  return (
    <ul className={styles.links} aria-label={label}>
      {items.map(({ kind, icon }) => (
        <li key={kind}>
          <Link className={styles.link} to={paymentPath(kind, accountId)}>
            <Icon name={icon} />
            {texts.payments.titles[kind]}
          </Link>
        </li>
      ))}
    </ul>
  )
}
