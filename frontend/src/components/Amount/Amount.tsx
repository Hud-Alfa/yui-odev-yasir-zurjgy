import { Fragment } from 'react'
import { texts } from '../../texts'
import { formatAmount } from './formatAmount'
import styles from './Amount.module.css'

interface AmountProps {
  /** API'den geldiği gibi, örneğin "1250.50". */
  value: string
  /** Doğruysa tutar DOM'a hiç yazılmaz. */
  hidden: boolean
}

export function Amount({ value, hidden }: AmountProps) {
  if (hidden) {
    return (
      <span className={styles.amount}>
        <span aria-hidden="true">₺••••••</span>
        <span className="visually-hidden">{texts.amount.hidden}</span>
      </span>
    )
  }

  const text = formatAmount(value)
  if (text === null) {
    return <span>{texts.amount.invalid}</span>
  }

  // Sığmayan tutar rakamların ortasından değil, binlik ayırıcıdan sonra bölünür.
  const groups = text.split(/(?<=\.)/)
  return (
    <span className={groups.length > 4 ? `${styles.amount} ${styles.long}` : styles.amount}>
      {groups.map((group, index) => (
        <Fragment key={index}>
          {index > 0 && <wbr />}
          {group}
        </Fragment>
      ))}
    </span>
  )
}
