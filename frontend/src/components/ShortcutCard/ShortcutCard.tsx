import { useId } from 'react'
import { Link } from 'react-router'
import { Icon, type IconName } from '../Icon/Icon'
import styles from './ShortcutCard.module.css'

type ShortcutCardProps = {
  icon: IconName
  title: string
  description: string
} & ({ to: string; onClick?: never } | { onClick: () => void; to?: never })

/** Küçük opak kart: bağlantı veya düğme. Ad yalnızca başlıktır, açıklama ek bilgi olarak okunur. */
export function ShortcutCard({ icon, title, description, to, onClick }: ShortcutCardProps) {
  const id = useId()
  const content = (
    <>
      <span className={styles.icon}>
        <Icon name={icon} />
      </span>
      <span className={styles.text}>
        <span className={styles.title} id={`${id}-title`}>
          {title}
        </span>
        <span className={styles.description} id={`${id}-description`}>
          {description}
        </span>
      </span>
    </>
  )
  const names = { 'aria-labelledby': `${id}-title`, 'aria-describedby': `${id}-description` }
  return to ? (
    <Link className={styles.card} to={to} {...names}>
      {content}
    </Link>
  ) : (
    <button type="button" className={styles.card} onClick={onClick} {...names}>
      {content}
    </button>
  )
}
