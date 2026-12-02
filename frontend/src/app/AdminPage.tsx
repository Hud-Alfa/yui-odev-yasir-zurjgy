import { apiOrigin } from '../api/client'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { texts } from '../texts'
import styles from './AdminPage.module.css'

/** Admin bu sürümde yalnızca bilgi görür; müşteri endpoint'leri çağrılmaz. */
export function AdminPage() {
  const copy = texts.admin
  // Scalar yalnızca geliştirmede açık; build'de bağlantı paketten çıkar.
  const scalar = import.meta.env.DEV && apiOrigin && (
    <a className={styles.link} href={`${apiOrigin}/scalar`} target="_blank" rel="noreferrer">
      {copy.scalar}
    </a>
  )

  return (
    <>
      <h1 className="visually-hidden">{copy.nav}</h1>
      <StatePanel icon="info" title={copy.title} action={scalar || undefined}>
        {copy.text}
      </StatePanel>
    </>
  )
}
