import { useNavigate } from 'react-router'
import { Button } from '../components/Button/Button'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { texts } from '../texts'
import styles from './ErrorPage.module.css'

const copy = texts.errors

export function NotFoundPage() {
  const navigate = useNavigate()

  return (
    <main className={styles.page}>
      <StatePanel
        icon="info"
        title={copy.notFoundTitle}
        action={<Button onClick={() => navigate('/login')}>{copy.goToLogin}</Button>}
      >
        {copy.notFound}
      </StatePanel>
    </main>
  )
}

/** Router'ın varsayılan hata ekranı hata ayrıntısını kullanıcıya gösterir. */
export function UnexpectedErrorPage() {
  return (
    <main className={styles.page}>
      <StatePanel
        icon="error"
        title={copy.unexpectedTitle}
        isError
        action={<Button onClick={() => location.reload()}>{copy.reload}</Button>}
      >
        {copy.unexpected}
      </StatePanel>
    </main>
  )
}
