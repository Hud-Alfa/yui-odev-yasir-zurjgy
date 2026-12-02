import { useState } from 'react'
import { Link } from 'react-router'
import type { ApiError } from '../api/client'
import type { AccountTransaction } from '../api/transactions'
import { Button } from '../components/Button/Button'
import { ShortcutCard } from '../components/ShortcutCard/ShortcutCard'
import { formatMonthShort } from '../features/dates'
import { errorMessage } from '../features/errorMessage'
import { TransactionList } from '../features/history/TransactionList/TransactionList'
import { Muted, TilePanel } from '../features/home/TilePanel/TilePanel'
import { paymentPath } from '../features/payments/paths'
import { readPending } from '../features/payments/rules'
import { type ClientReport, maxPerAccount } from '../features/reports/clientReport'
import { FlowChart } from '../features/reports/FlowChart/FlowChart'
import { texts } from '../texts'
import styles from './HomeTiles.module.css'

const copy = texts.home
// Az kayıt; alçak pencerede liste kendi kutusunda kayar, geri kalanı "Tümünü gör" ile geçmişte (K56).
const recentLimit = 3
const paymentKinds = [
  { kind: 'transfer', icon: 'arrowOut' },
  { kind: 'deposit', icon: 'arrowIn' },
  { kind: 'withdrawal', icon: 'wallet' },
] as const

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
    <TilePanel title={title} subtitle={copy.flowNote} className={className} variant="glass">
      {state.kind === 'ready' ? (
        <>
          <FlowChart className={styles.chart} periods={state.report.periods} label={formatMonthShort} title={title} hidden={hidden} />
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
  const items: AccountTransaction[] = state.kind === 'ready' ? state.report.recent.slice(0, recentLimit) : []
  return (
    <TilePanel title={title} className={className}>
      {/* oxlint-disable-next-line jsx-a11y/no-noninteractive-tabindex -- kayan liste klavyeyle de kaydırılabilsin (WCAG 2.1.1) */}
      <div className={styles.scroll} role="group" aria-label={title} tabIndex={0}>
        {state.kind !== 'ready' ? (
          <PanelProblem state={state} title={title} />
        ) : items.length === 0 ? (
          <Muted>{copy.recentEmpty}</Muted>
        ) : (
          <TransactionList items={items} amountsHidden={hidden} label={title} />
        )}
      </div>
      {state.kind === 'ready' && (
        <Link className={styles.link} to={historyPath}>
          {copy.allHistory}
        </Link>
      )}
    </TilePanel>
  )
}

/** Para işlemleri, rapor ve yeni hesap; tek cam panel, içindeki kartlar opak (iç içe cam yok). Sonucu belirsiz işlem varsa önce ona yönlendirir. */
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
    <TilePanel title={title} className={className} variant="glass">
      {!active && <Muted>{texts.payments.quickBlocked}</Muted>}
      {active && pending && (
        <Link className={styles.link} to={paymentPath('authorizationId' in pending ? 'transfer' : 'deposit')}>
          {texts.payments.pendingLink}
        </Link>
      )}
      <ul className={styles.shortcuts} aria-label={title}>
        {active &&
          paymentKinds.map(({ kind, icon }) => (
            <li key={kind}>
              <ShortcutCard
                icon={icon}
                title={texts.payments.titles[kind]}
                description={copy.hints[kind]}
                to={paymentPath(kind, accountId)}
              />
            </li>
          ))}
        <li>
          <ShortcutCard icon="chart" title={copy.report} description={copy.hints.report} to="/reports" />
        </li>
        {onNewAccount && (
          <li>
            <ShortcutCard
              icon="plus"
              title={copy.newAccount}
              description={copy.hints.newAccount}
              onClick={onNewAccount}
            />
          </li>
        )}
      </ul>
    </TilePanel>
  )
}
