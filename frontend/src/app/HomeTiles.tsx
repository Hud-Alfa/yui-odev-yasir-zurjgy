import { useCallback, useState } from 'react'
import { Link } from 'react-router'
import { getMovementTotals } from '../api/reports'
import { listTransactions } from '../api/transactions'
import { Amount } from '../components/Amount/Amount'
import { Button } from '../components/Button/Button'
import { formatMonth, monthRange } from '../features/dates'
import { errorMessage } from '../features/errorMessage'
import { TransactionList } from '../features/history/TransactionList/TransactionList'
import { Muted, TilePanel } from '../features/home/TilePanel/TilePanel'
import { paymentPath } from '../features/payments/paths'
import { QuickLinks } from '../features/payments/QuickLinks'
import { readPending } from '../features/payments/rules'
import type { Session } from '../storage/session'
import { texts } from '../texts'
import styles from './HomeTiles.module.css'
import { type Resource, useResource } from './useResource'

const copy = texts.home

interface TileProps {
  session: Session
  /** Seçili hesap; liste yüklenmediyse veya hesap yoksa null. */
  account: { id: string; accountNumber: string } | null
  /** Hesap listesinin durumu; seçili hesap yokken ne yazılacağını belirler. */
  listKind: 'loading' | 'error' | 'ready'
  hidden: boolean
}

/** Kutunun kendi hatası; sayfanın geri kalanı çalışmaya devam eder. */
function TileState<T>({ resource, title, onRetry }: { resource: Resource<T>; title: string; onRetry: () => void }) {
  if (resource.kind === 'loading') return <Muted>{copy.loading}</Muted>
  if (resource.kind !== 'error') return null
  return (
    <div className={styles.problem}>
      <Muted>{errorMessage(resource.error)}</Muted>
      <Button variant="outline" aria-label={`${title}: ${texts.common.retry}`} onClick={onRetry}>
        {texts.common.retry}
      </Button>
    </div>
  )
}

function NoAccount({ listKind }: { listKind: TileProps['listKind'] }) {
  return <Muted>{listKind === 'ready' ? copy.noAccounts : listKind === 'loading' ? copy.loading : copy.listFailed}</Muted>
}

export function RecentTransactionsTile({ session, account, listKind, hidden }: TileProps) {
  const id = account?.id
  const load = useCallback(
    (signal: AbortSignal) => listTransactions(session, id!, { sort: '-createdAt' }, { limit: 5, signal }),
    [session, id],
  )
  const [recent, retry] = useResource(id ? load : null)
  const title = copy.tileTitles.recent

  return (
    <TilePanel title={title} subtitle={account ? copy.accountNumber(account.accountNumber) : undefined}>
      {!account ? (
        <NoAccount listKind={listKind} />
      ) : recent.kind === 'ready' ? (
        <>
          {recent.data.items.length === 0 ? (
            <Muted>{texts.history.empty}</Muted>
          ) : (
            <TransactionList items={recent.data.items} amountsHidden={hidden} />
          )}
          <Link className={styles.link} to={`/accounts/${encodeURIComponent(account.id)}`}>
            {copy.allHistory}
          </Link>
        </>
      ) : (
        <TileState resource={recent} title={title} onRetry={retry} />
      )}
    </TilePanel>
  )
}

export function MonthSummaryTile({ session, account, listKind, hidden }: TileProps) {
  const id = account?.id
  // Ay, kutu açıldığında belirlenir; ay dönerse sayfaya yeniden gelince güncellenir.
  const [{ from, to }] = useState(() => monthRange(new Date()))
  const load = useCallback(
    (signal: AbortSignal) => getMovementTotals(session, id!, { from, to }, signal),
    [session, id, from, to],
  )
  const [totals, retry] = useResource(id ? load : null)
  const title = copy.tileTitles.month
  const subtitle = account ? `${formatMonth(from)} · ${copy.accountNumber(account.accountNumber)}` : formatMonth(from)

  return (
    <TilePanel title={title} subtitle={subtitle}>
      {!account ? (
        <NoAccount listKind={listKind} />
      ) : totals.kind === 'ready' ? (
        <>
          <dl className={styles.totals}>
            <div>
              <dt>{copy.month.opening}</dt>
              <dd>
                <Amount value={totals.data.openingBalance} hidden={hidden} />
              </dd>
            </div>
            <div>
              <dt>{copy.month.in}</dt>
              <dd>
                <Amount value={totals.data.in} hidden={hidden} />
              </dd>
            </div>
            <div>
              <dt>{copy.month.out}</dt>
              <dd>
                <Amount value={totals.data.out} hidden={hidden} />
              </dd>
            </div>
            <div>
              <dt>{copy.month.closing}</dt>
              <dd>
                <Amount value={totals.data.closingBalance} hidden={hidden} />
              </dd>
            </div>
          </dl>
          <Muted>{copy.month.note}</Muted>
        </>
      ) : (
        <TileState resource={totals} title={title} onRetry={retry} />
      )}
    </TilePanel>
  )
}

/** Para gönder / Yükle / Çek; sonucu belirsiz işlem varsa önce ona yönlendirir. */
export function QuickActionsTile({ userId, accountId, active }: { userId: string; accountId?: string; active: boolean }) {
  const [pending] = useState(() => readPending(userId))
  const title = copy.tileTitles.quick
  return (
    <TilePanel title={title}>
      {!active ? (
        <Muted>{texts.payments.quickBlocked}</Muted>
      ) : (
        <>
          {pending && (
            <Link className={styles.link} to={paymentPath('authorizationId' in pending ? 'transfer' : 'deposit')}>
              {texts.payments.pendingLink}
            </Link>
          )}
          <QuickLinks accountId={accountId} label={title} />
        </>
      )}
    </TilePanel>
  )
}
