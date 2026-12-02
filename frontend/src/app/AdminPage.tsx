import { useCallback, useState } from 'react'
import { useOutletContext } from 'react-router'
import { apiOrigin } from '../api/client'
import { type CustomerStatus, customerStatuses, listCustomers } from '../api/customers'
import { Alert } from '../components/Alert/Alert'
import { Button } from '../components/Button/Button'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { Tabs } from '../components/Tabs/Tabs'
import { CustomerList } from '../features/admin/CustomerList/CustomerList'
import { errorMessage } from '../features/errorMessage'
import { texts } from '../texts'
import pageStyles from './AccountPages.module.css'
import styles from './AdminPage.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.admin
const tabs = customerStatuses.map((value) => ({ value, label: copy.tab[value] }))

export function AdminPage() {
  const { session } = useOutletContext<SignedIn>()
  const [status, setStatus] = useState<CustomerStatus>('PendingApproval')
  const [page, setPage] = useState(1)
  const load = useCallback(
    (signal: AbortSignal) => listCustomers(session, status, page, signal),
    [session, status, page],
  )
  const [customers, reload] = useResource(load)
  // Bekleyenler kuyruk gibi işlenir: işlenen satır düşer, kalanlar ilk sayfaya kayar; sayfa düğmesi yok.
  const queue = status === 'PendingApproval'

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

      <Tabs
        label={copy.tabs}
        tabs={tabs}
        value={status}
        onChange={(next) => {
          setStatus(next)
          setPage(1)
        }}
      >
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
            {queue && customers.data.hasNext && <Alert tone="info">{copy.more}</Alert>}
            {/* key: sekme veya sayfa değişince önceki listenin işlenmiş satırları ve formu taşınmaz. */}
            <CustomerList
              key={`${status}-${page}`}
              session={session}
              status={status}
              items={customers.data.items}
              onExhausted={customers.data.hasNext ? reload : undefined}
            />
            {!queue && (page > 1 || customers.data.hasNext) && (
              <nav className={styles.pager} aria-label={copy.pages}>
                <Button variant="outline" disabled={page === 1} onClick={() => setPage(page - 1)}>
                  {copy.previous}
                </Button>
                <span className={styles.pageNumber}>
                  {copy.pageLabel(page)}
                </span>
                <Button variant="outline" disabled={!customers.data.hasNext} onClick={() => setPage(page + 1)}>
                  {copy.next}
                </Button>
              </nav>
            )}
          </>
        )}
      </Tabs>
    </div>
  )
}
