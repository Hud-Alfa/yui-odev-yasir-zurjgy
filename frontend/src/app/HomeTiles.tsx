import { useState } from 'react'
import { Link } from 'react-router'
import type { ApiError } from '../api/client'
import type { AccountTransaction } from '../api/transactions'
import { Button } from '../components/Button/Button'
import { Icon } from '../components/Icon/Icon'
import { formatMonthShort } from '../features/dates'
import { errorMessage } from '../features/errorMessage'
import { TransactionList } from '../features/history/TransactionList/TransactionList'
import { Muted, TilePanel } from '../features/home/TilePanel/TilePanel'
import { paymentPath } from '../features/payments/paths'
import { QuickLinks } from '../features/payments/QuickLinks'
import { readPending } from '../features/payments/rules'
import { type ClientReport, maxPerAccount } from '../features/reports/clientReport'
import { FlowChart } from '../features/reports/FlowChart/FlowChart'
import { texts } from '../texts'
import styles from './HomeTiles.module.css'

const copy = texts.home

/** Hesap listesi ve işlemlerden türeyen kutuların ortak durumu. */
export type PanelState =
  | { kind: 'loading' }
  | { kind: 'noAccounts' }
  | { kind: 'error'; error?: ApiError; onRetry?: () => void }
  | { kind: 'ready'; report: ClientReport; truncated: boolean }

function PanelProblem({ state, title }: { state: Exclude<PanelState, { kind: 'ready' }>; title: string }) {
  if (state.kind === 'loading') return <Muted>{copy.loading}</Muted>
  if (state.kind === 'noAccounts') return <Muted>{copy.noAccounts}</Muted>
  return (
    <div className={styles.problem}>
      <Muted>{state.error ? errorMessage(state.error) : copy.listFailed}</Muted>
      {state.onRetry && (
        <Button variant="outline" aria-label={`${title}: ${texts.common.retry}`} onClick={state.onRetry}>
          {texts.common.retry}
        </Button>
      )}
    </div>
  )
}

export function FlowPanel({ state, hidden, className }: { state: PanelState; hidden: boolean; className?: string }) {
  const title = copy.flowTitle
  return (
    <TilePanel title={title} subtitle={copy.flowNote} className={className}>
      {state.kind === 'ready' ? (
        <>
          <FlowChart periods={state.report.periods} label={formatMonthShort} title={title} hidden={hidden} />
          {state.truncated && <Muted>{copy.truncated(maxPerAccount)}</Muted>}
        </>
      ) : (
        <PanelProblem state={state} title={title} />
      )}
    </TilePanel>
  )
}

export function RecentPanel({
  state,
  hidden,
  historyPath,
  className,
}: {
  state: PanelState
  hidden: boolean
  historyPath: string
  className?: string
}) {
  const title = copy.recent
  const items: AccountTransaction[] = state.kind === 'ready' ? state.report.recent : []
  return (
    <TilePanel title={title} className={className}>
      {state.kind !== 'ready' ? (
        <PanelProblem state={state} title={title} />
      ) : items.length === 0 ? (
        <Muted>{copy.recentEmpty}</Muted>
      ) : (
        <TransactionList items={items} amountsHidden={hidden} label={title} />
      )}
      {state.kind === 'ready' && (
        <Link className={styles.link} to={historyPath}>
          {copy.allHistory}
        </Link>
      )}
    </TilePanel>
  )
}

/** Para işlemleri, rapor ve yeni hesap; sonucu belirsiz işlem varsa önce ona yönlendirir. */
export function ShortcutsPanel({
  userId,
  accountId,
  active,
  onNewAccount,
  className,
}: {
  userId: string
  accountId?: string
  active: boolean
  onNewAccount?: () => void
  className?: string
}) {
  const [pending] = useState(() => readPending(userId))
  const title = copy.shortcuts
  return (
    <TilePanel title={title} className={className}>
      {!active && <Muted>{texts.payments.quickBlocked}</Muted>}
      {active && pending && (
        <Link className={styles.link} to={paymentPath('authorizationId' in pending ? 'transfer' : 'deposit')}>
          {texts.payments.pendingLink}
        </Link>
      )}
      <div className={styles.shortcuts}>
        {active && <QuickLinks accountId={accountId} label={texts.payments.quick} />}
        <ul className={styles.extra} aria-label={title}>
          <li>
            <Link className={styles.shortcut} to="/reports">
              <Icon name="chart" />
              {copy.report}
            </Link>
          </li>
          {onNewAccount && (
            <li>
              <button type="button" className={styles.shortcut} onClick={onNewAccount}>
                <Icon name="plus" />
                {copy.newAccount}
              </button>
            </li>
          )}
        </ul>
      </div>
    </TilePanel>
  )
}
