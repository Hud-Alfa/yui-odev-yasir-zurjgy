import { useCallback } from 'react'
import { Link, useLocation, useOutletContext, useParams } from 'react-router'
import { getAccount } from '../api/accounts'
import { AccountCard, type CardTone } from '../components/AccountCard/AccountCard'
import { Button } from '../components/Button/Button'
import { Icon } from '../components/Icon/Icon'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { MovementReport } from '../features/accounts/MovementReport/MovementReport'
import { tones } from '../features/accounts/tones'
import { QuickLinks } from '../features/payments/QuickLinks'
import { errorMessage, isMissing } from '../features/errorMessage'
import { texts } from '../texts'
import { AccountHistory } from './AccountHistory'
import styles from './AccountPages.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.accounts.detail

function BackLink({ to, children }: { to: string; children: string }) {
  return (
    <Link className={styles.back} to={to}>
      <Icon name="chevronLeft" />
      {children}
    </Link>
  )
}

export function AccountDetailPage() {
  const { session } = useOutletContext<SignedIn>()
  const { id = '' } = useParams()
  const state: unknown = useLocation().state
  // Kart rengi Hesaplarım'daki sıradan gelir; doğrudan açılırsa ilk düzen kullanılır.
  const passed = (state as { tone?: unknown } | null)?.tone
  const tone: CardTone = tones.includes(passed as CardTone) ? (passed as CardTone) : 'bottle'

  const load = useCallback((signal: AbortSignal) => getAccount(session, id, signal), [session, id])
  const [account, retry] = useResource(load)

  return (
    <div className={styles.page}>
      <div className={`surface ${styles.header}`}>
        <BackLink to="/accounts">{copy.back}</BackLink>
        <h1 className={styles.title}>{copy.title}</h1>
        {/* Toplu özet tek hesaba bağlı değil: Raporlar tüm hesaplarla açılır, oradan daraltılır. */}
        <Link className={styles.back} to="/reports">
          {copy.allReports}
        </Link>
      </div>

      {account.kind === 'loading' && (
        <p className={`surface ${styles.muted}`} role="status">
          {copy.loading}
        </p>
      )}

      {account.kind === 'error' &&
        (isMissing(account.error) ? (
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
            {errorMessage(account.error)}
          </StatePanel>
        ))}

      {account.kind === 'ready' && (
        <>
          <div className={`surface ${styles.card}`}>
            <AccountCard {...account.data} tone={tone} balanceHidden={false} />
          </div>
          {account.data.status === 'Active' && (
            <div className="surface">
              <QuickLinks accountId={account.data.id} label={texts.payments.quick} />
            </div>
          )}
          <AccountHistory session={session} accountId={account.data.id} />
          <MovementReport session={session} accountId={account.data.id} />
        </>
      )}
    </div>
  )
}
