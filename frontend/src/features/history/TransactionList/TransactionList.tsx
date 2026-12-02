import type { Ref } from 'react'
import { Link } from 'react-router'
import type { AccountTransaction } from '../../../api/transactions'
import { Amount } from '../../../components/Amount/Amount'
import { Icon } from '../../../components/Icon/Icon'
import { texts } from '../../../texts'
import { formatDateTime } from '../../dates'
import { statusIcons } from '../status'
import styles from './TransactionList.module.css'

const copy = texts.history

const transactionPath = (reference: string) => `/transactions/${encodeURIComponent(reference)}`

interface TransactionListProps {
  items: AccountTransaction[]
  amountsHidden?: boolean
  listRef?: Ref<HTMLUListElement>
  label?: string
}

/** Her satır işlem detayına giden bir bağlantıdır; yön ve durum renkle birlikte metin ve ikonla da yazılır. */
export function TransactionList({ items, amountsHidden = false, listRef, label = copy.listLabel }: TransactionListProps) {
  return (
    <ul className={styles.list} aria-label={label} ref={listRef}>
      {items.map((item) => {
        const incoming = item.direction === 'Credit'
        return (
          <li key={item.reference}>
            <Link className={styles.row} to={transactionPath(item.reference)}>
              <span className={incoming ? `${styles.direction} ${styles.in}` : styles.direction}>
                <Icon name={incoming ? 'arrowIn' : 'arrowOut'} />
              </span>
              <span className={styles.main}>
                <span className={styles.title}>
                  {copy.types[item.type]} · {copy.directions[item.direction]}
                </span>
                <span className={styles.meta}>
                  <time dateTime={item.createdAt}>{formatDateTime(item.createdAt)}</time> · {item.reference}
                </span>
              </span>
              <span className={styles.side}>
                <span className={incoming ? `${styles.amount} ${styles.in}` : styles.amount}>
                  <span aria-hidden="true">{incoming ? '+' : '−'}</span>
                  <Amount value={item.amount} hidden={amountsHidden} />
                </span>
                <span className={`${styles.status} ${styles[item.status]}`}>
                  <Icon name={statusIcons[item.status]} />
                  {copy.statuses[item.status]}
                </span>
                {item.balanceAfter && (
                  <span className={styles.meta}>
                    {copy.balanceAfter} <Amount value={item.balanceAfter} hidden={amountsHidden} />
                  </span>
                )}
              </span>
            </Link>
          </li>
        )
      })}
    </ul>
  )
}
