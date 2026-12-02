import { useCallback } from 'react'
import { useOutletContext } from 'react-router'
import { apiOrigin } from '../api/client'
import { listPendingCustomers } from '../api/customers'
import { Alert } from '../components/Alert/Alert'
import { Button } from '../components/Button/Button'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { PendingCustomers } from '../features/admin/PendingCustomers/PendingCustomers'
import { errorMessage } from '../features/errorMessage'
import { texts } from '../texts'
import pageStyles from './AccountPages.module.css'
import styles from './AdminPage.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.admin

export function AdminPage() {
  const { session } = useOutletContext<SignedIn>()
  const load = useCallback((signal: AbortSignal) => listPendingCustomers(session, signal), [session])
  const [customers, reload] = useResource(load)

  return (
    <div className={pageStyles.page}>
      <div className={`surface ${pageStyles.header}`}>
        <h1 className={pageStyles.title}>{copy.title}</h1>
        {/* Scalar yalnızca geliştirmede açık; build'de bağlantı paketten çıkar. */}
        {import.meta.env.DEV && apiOrigin && (
          <a className={styles.link} href={`${apiOrigin}/scalar`} target="_blank" rel="noreferrer">
            {copy.scalar}
          </a>
        )}
      </div>

      {customers.kind === 'loading' && (
        <p className={`surface ${pageStyles.muted}`} role="status">
          {copy.loading}
        </p>
      )}

      {customers.kind === 'error' && (
        <StatePanel
          icon="error"
          title={copy.loadError}
          isError
          action={<Button onClick={reload}>{texts.common.retry}</Button>}
        >
          {errorMessage(customers.error)}
        </StatePanel>
      )}

      {customers.kind === 'ready' && (
        <>
          {customers.data.hasNext && <Alert tone="info">{copy.more}</Alert>}
          <PendingCustomers session={session} items={customers.data.items} />
        </>
      )}
    </div>
  )
}
