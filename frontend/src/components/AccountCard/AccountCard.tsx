import { texts } from '../../texts'
import { Amount } from '../Amount/Amount'
import { Wordmark } from '../Brand/Brand'
import { Ribbon } from '../Ribbon/Ribbon'
import { type AccountStatus, StatusBadge } from '../StatusBadge/StatusBadge'
import styles from './AccountCard.module.css'

/** Hesabın türünü veya durumunu değil, listedeki sırasını gösterir. */
export type CardTone = 'bottle' | 'forest' | 'pebble'

interface AccountCardProps {
  accountNumber: string
  currency: string
  balance: string
  status: AccountStatus
  tone: CardTone
  balanceHidden: boolean
}

export function AccountCard({
  accountNumber,
  currency,
  balance,
  status,
  tone,
  balanceHidden,
}: AccountCardProps) {
  const title = texts.accounts.cardTitle(currency)

  return (
    <article
      className={`${styles.card} ${styles[tone]}`}
      aria-label={`${title}, ${texts.accounts.number} ${accountNumber}`}
    >
      <div className={styles.top}>
        <div className={styles.heading}>
          <p className={styles.brand}>
            <Wordmark />
          </p>
          <p className={styles.secondary}>{title}</p>
        </div>
        <Ribbon />
      </div>
      <div className={styles.details}>
        <p className={styles.secondary}>{texts.accounts.balance}</p>
        <p className={styles.balance}>
          <Amount value={balance} hidden={balanceHidden} />
        </p>
        <div className={styles.footer}>
          <p className={styles.number}>
            <span className={styles.secondary}>{texts.accounts.number}</span> {accountNumber}
          </p>
          <StatusBadge status={status} />
        </div>
      </div>
    </article>
  )
}
