import { useCallback } from 'react'
import { listAccounts } from '../api/accounts'
import { useLocation, useNavigate, useOutletContext, useParams } from 'react-router'
import { getTransaction, type TransactionAccount } from '../api/transactions'
import { Amount } from '../components/Amount/Amount'
import { Button } from '../components/Button/Button'
import { Icon } from '../components/Icon/Icon'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { formatDateTime } from '../features/dates'
import { errorMessage, isMissing } from '../features/errorMessage'
import { directionOf, statusIcons } from '../features/history/status'
import { texts } from '../texts'
import styles from './AccountPages.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.transaction

function AccountText({ account, own }: { account: TransactionAccount; own: boolean }) {
  return (
    <span className={styles.account}>
      <span>{account.maskedName ? `${account.accountNumber} · ${account.maskedName}` : account.accountNumber}</span>
      {own && <span className={styles.ownBadge}>{copy.own}</span>}
    </span>
  )
}

/** Adreste yalnızca işlem numarası bulunur. */
export function TransactionPage() {
  const { session, user } = useOutletContext<SignedIn>()
  const { reference = '' } = useParams()
  const location = useLocation()
  const navigate = useNavigate()
  const load = useCallback((signal: AbortSignal) => getTransaction(session, reference, signal), [session, reference])
  const [transaction, retry] = useResource(load)
  const loadOwn = useCallback(
    (signal: AbortSignal) => listAccounts(session, user.customerId ?? '', signal),
    [session, user.customerId],
  )
  // Hesaplar okunamazsa işlem yine gösterilir; yalnızca "Kendi hesabım" işareti ve yön eksik kalır.
  const [accounts] = useResource(loadOwn)
  const own = new Set(accounts.kind === 'ready' ? accounts.data.map((account) => account.accountNumber) : [])
  const direction = transaction.kind === 'ready' ? directionOf(transaction.data, own) : undefined

  return (
    <div className={styles.page}>
      <div className={`surface ${styles.header}`}>
        <button
          type="button"
          className={styles.back}
          // Uygulamaya bu sayfadan girildiyse geri gidilecek bir sayfa yoktur.
          onClick={() => (location.key === 'default' ? navigate('/accounts') : navigate(-1))}
        >
          <Icon name="chevronLeft" />
          {copy.back}
        </button>
        <h1 className={styles.title}>{copy.title}</h1>
      </div>

      {transaction.kind === 'loading' && (
        <p className={`surface ${styles.muted}`} role="status">
          {copy.loading}
        </p>
      )}

      {transaction.kind === 'error' &&
        (isMissing(transaction.error) ? (
          <StatePanel icon="info" title={copy.notFoundTitle} isError>
            {copy.notFound}
          </StatePanel>
        ) : (
          <StatePanel
            icon="error"
            title={copy.errorTitle}
            isError
            action={<Button onClick={retry}>{texts.common.retry}</Button>}
          >
            {errorMessage(transaction.error)}
          </StatePanel>
        ))}

      {transaction.kind === 'ready' && (
        <dl className={`surface ${styles.details}`}>
          <dt>{copy.reference}</dt>
          <dd>{transaction.data.reference}</dd>
          <dt>{copy.type}</dt>
          <dd>{texts.history.types[transaction.data.type]}</dd>
          <dt>{copy.status}</dt>
          <dd className={`${styles.status} ${styles[transaction.data.status]}`}>
            <Icon name={statusIcons[transaction.data.status]} />
            {texts.history.statuses[transaction.data.status]}
          </dd>
          <dt>{copy.amount}</dt>
          <dd>
            <Amount value={transaction.data.amount} hidden={false} /> {transaction.data.currency}
          </dd>
          <dt>{copy.createdAt}</dt>
          <dd>{formatDateTime(transaction.data.createdAt)}</dd>
          {transaction.data.completedAt && (
            <>
              <dt>{copy.completedAt}</dt>
              <dd>{formatDateTime(transaction.data.completedAt)}</dd>
            </>
          )}
          {direction && (
            <>
              <dt>{copy.direction}</dt>
              <dd className={styles.status}>
                <Icon name={direction === 'in' ? 'arrowIn' : 'arrowOut'} />
                {copy.directions[direction]}
              </dd>
            </>
          )}
          {transaction.data.sourceAccount && (
            <>
              <dt>{copy.source}</dt>
              <dd>
                <AccountText
                  account={transaction.data.sourceAccount}
                  own={own.has(transaction.data.sourceAccount.accountNumber)}
                />
              </dd>
            </>
          )}
          {transaction.data.destinationAccount && (
            <>
              <dt>{copy.destination}</dt>
              <dd>
                <AccountText
                  account={transaction.data.destinationAccount}
                  own={own.has(transaction.data.destinationAccount.accountNumber)}
                />
              </dd>
            </>
          )}
          {transaction.data.description && (
            <>
              <dt>{copy.description}</dt>
              <dd>{transaction.data.description}</dd>
            </>
          )}
        </dl>
      )}

      {transaction.kind === 'ready' && accounts.kind === 'error' && (
        <p className={`surface ${styles.muted}`}>{copy.ownAccountsFailed}</p>
      )}
    </div>
  )
}
