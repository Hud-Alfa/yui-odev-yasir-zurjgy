import { useCallback } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router'
import { listAccounts } from '../api/accounts'
import { Button } from '../components/Button/Button'
import { SelectField } from '../components/SelectField/SelectField'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { errorMessage } from '../features/errorMessage'
import { texts } from '../texts'
import { AccountHistory } from './AccountHistory'
import styles from './AccountPages.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.historyPage

/** Hesap seçilip geçmişi süzülür; cursor tek hesaba bağlı olduğu için tüm hesaplar birlikte listelenmez. */
export function HistoryPage() {
  const { session, user } = useOutletContext<SignedIn>()
  const [params, setParams] = useSearchParams()
  const load = useCallback(
    (signal: AbortSignal) => listAccounts(session, user.customerId ?? '', signal),
    [session, user.customerId],
  )
  const [accounts, retry] = useResource(load)
  const list = accounts.kind === 'ready' ? accounts.data : []
  const wanted = params.get('account')
  const selected = list.find((account) => account.id === wanted) ?? list[0]

  return (
    <div className={styles.page}>
      <div className={`surface ${styles.header}`}>
        <h1 className={styles.title}>{copy.title}</h1>
        {list.length > 0 && selected && (
          <>
            <SelectField
              label={copy.account}
              value={selected.id}
              options={list.map((account) => ({
                value: account.id,
                label: texts.home.accountNumber(account.accountNumber),
              }))}
              onChange={(event) => setParams({ account: event.target.value }, { replace: true })}
            />
            <Link className={styles.back} to={`/accounts/${encodeURIComponent(selected.id)}`}>
              {copy.detail}
            </Link>
          </>
        )}
      </div>

      {accounts.kind === 'loading' && (
        <p className={`surface ${styles.muted}`} role="status">
          {texts.accounts.loading}
        </p>
      )}
      {accounts.kind === 'error' && (
        <StatePanel
          icon="error"
          title={texts.accounts.errorTitle}
          isError
          action={<Button onClick={retry}>{texts.common.retry}</Button>}
        >
          {errorMessage(accounts.error)}
        </StatePanel>
      )}
      {accounts.kind === 'ready' && list.length === 0 && (
        <StatePanel icon="wallet" title={texts.accounts.emptyTitle}>
          {texts.accounts.empty}
        </StatePanel>
      )}
      {selected && <AccountHistory key={selected.id} session={session} accountId={selected.id} />}
    </div>
  )
}
