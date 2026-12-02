import { useCallback, useState } from 'react'
import { useOutletContext } from 'react-router'
import { getMe } from '../api/auth'
import { formatAmount } from '../components/Amount/formatAmount'
import { Alert } from '../components/Alert/Alert'
import { Button } from '../components/Button/Button'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { errorMessage } from '../features/errorMessage'
import { LimitForm } from '../features/payments/LimitForm'
import { PinSetup } from '../features/payments/PinSetup'
import { ProfileSection } from '../features/profile/ProfileSection'
import styles from '../features/payments/Payments.module.css'
import type { User } from '../storage/session'
import { texts } from '../texts'
import pageStyles from './AccountPages.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.settings
const money = (amount: string) => formatAmount(amount) ?? amount

/** Kişisel, sistem ve geçerli limit (K44); değerler her açılışta /me'den okunur. */
export function SettingsPage() {
  const { session, user } = useOutletContext<SignedIn>()
  const load = useCallback((signal: AbortSignal) => getMe(session, signal), [session])
  const [me, retry] = useResource(load)
  const [pinOpen, setPinOpen] = useState(false)
  const [pinDone, setPinDone] = useState(false)
  // Yeniden okurken eski değerler ekranda kalır; formun bildirimi kaybolmaz.
  const [last, setLast] = useState<User | null>(null)
  if (me.kind === 'ready' && me.data !== last) setLast(me.data)
  const data = me.kind === 'ready' ? me.data : me.kind === 'loading' ? last : null

  return (
    <div className={pageStyles.page}>
      <div className={`surface ${pageStyles.header}`}>
        <h1 className={pageStyles.title}>{copy.title}</h1>
      </div>
      {/* Profil /me'den bağımsız yüklenir; biri hata verirse diğeri çalışır. */}
      {user.customerId && <ProfileSection session={session} customerId={user.customerId} />}
      {me.kind === 'loading' && !data && (
        <p className={`surface ${pageStyles.muted}`} role="status">
          {copy.loading}
        </p>
      )}
      {me.kind === 'error' && (
        <StatePanel
          icon="error"
          title={copy.errorTitle}
          isError
          action={<Button onClick={retry}>{texts.common.retry}</Button>}
        >
          {errorMessage(me.error)}
        </StatePanel>
      )}
      {data && (
        <>
          <section className={`surface ${styles.panel}`} aria-labelledby="limits-title">
            <h2 className={styles.sectionTitle} id="limits-title">
              {copy.limitsTitle}
            </h2>
            {data.limits ? (
              <dl className={styles.summary}>
                <dt>{copy.personal}</dt>
                <dd>{data.limits.personal === null ? copy.none : money(data.limits.personal)}</dd>
                <dt>{copy.system}</dt>
                <dd>{money(data.limits.system)}</dd>
                <dt>{copy.effective}</dt>
                <dd className={styles.amount}>{money(data.limits.effective)}</dd>
              </dl>
            ) : (
              <p className={styles.muted}>{texts.problems.invalid}</p>
            )}
            <p className={styles.muted}>{copy.limitsNote}</p>
            {data.pinStatus === 'Set' && <LimitForm session={session} onChanged={retry} />}
          </section>
          {data.pinStatus && (
            <section className={`surface ${styles.panel}`} aria-labelledby="pin-title">
              <h2 className={styles.sectionTitle} id="pin-title">
                {copy.pinTitle}
              </h2>
              <p>{copy.pinStatus[data.pinStatus]}</p>
              {pinDone && <Alert tone="success">{texts.pin.done}</Alert>}
              {data.pinStatus !== 'Set' || pinOpen ? (
                <PinSetup
                  session={session}
                  locked={data.pinStatus === 'Locked'}
                  onDone={() => {
                    setPinOpen(false)
                    setPinDone(true)
                    retry()
                  }}
                />
              ) : (
                <Button variant="outline" onClick={() => setPinOpen(true)}>
                  {copy.resetPin}
                </Button>
              )}
            </section>
          )}
        </>
      )}
    </div>
  )
}
