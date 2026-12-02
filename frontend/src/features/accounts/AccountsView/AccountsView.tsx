import { type ReactNode, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import { AccountCard } from '../../../components/AccountCard/AccountCard'
import { Button } from '../../../components/Button/Button'
import { GlassPanel } from '../../../components/GlassPanel/GlassPanel'
import { Icon } from '../../../components/Icon/Icon'
import { NewAccountTile, type NewAccountTileProps } from '../../../components/NewAccountTile/NewAccountTile'
import { StatePanel } from '../../../components/StatePanel/StatePanel'
import type { AccountStatus } from '../../../components/StatusBadge/StatusBadge'
import { texts } from '../../../texts'
import { tones } from '../tones'
import styles from './AccountsView.module.css'

/** API'nin hesap cevabından ekranın kullandığı alanlar. */
export interface AccountSummary {
  id: string
  accountNumber: string
  currency: string
  balance: string
  status: AccountStatus
}

export type AccountsState =
  | { kind: 'loading' }
  | { kind: 'error'; message: string; onRetry: () => void }
  /** Hesaplar API'nin sırasındadır; kart düzeni bu sıradan gelir. */
  | { kind: 'ready'; accounts: AccountSummary[] }

interface AccountsViewProps {
  state: AccountsState
  /** Yoksa yeni hesap kutusu gösterilmez. */
  newAccount?: NewAccountTileProps
  /** Yeni hesap açılamıyorsa kutunun yerinde gösterilen açıklama. */
  newAccountBlocked?: string
  /** Verilirse kartlar bu adrese giden bağlantı olur. */
  accountPath?: (id: string) => string
  /** Verilirse bakiye gizleme sayfadaki diğer tutarlarla ortak olur. */
  balances?: { hidden: boolean; onToggle: () => void }
  /** Ana sayfa: tek yüzey, küçük kartlar yatay şeritte. */
  compact?: boolean
  /** Verilirse başlıktaki hesap sayısının yerine geçer (ör. toplam bakiye). */
  summary?: ReactNode
}

export function AccountsView({
  state,
  newAccount,
  newAccountBlocked,
  accountPath,
  balances,
  compact = false,
  summary,
}: AccountsViewProps) {
  const copy = texts.accounts
  const [ownHidden, setOwnHidden] = useState(false)
  const balancesHidden = balances?.hidden ?? ownHidden
  const setBalancesHidden = balances ? balances.onToggle : () => setOwnHidden(!ownHidden)
  const accounts = state.kind === 'ready' ? state.accounts : []
  // Sıkışık görünümde iç bölümler ayrı kart değil, tek yüzeyin parçasıdır.
  const surface = compact ? '' : 'surface '
  // Şeritte onay ve hata kartı uzatır; sıkışık görünümde onay şeridin altına çıkar.
  const detached = compact && newAccount !== undefined && newAccount.step !== 'idle'
  const startItem = useRef<HTMLLIElement>(null)
  const confirmRow = useRef<HTMLDivElement>(null)
  const wasDetached = useRef(detached)

  // Basılan düğme ekrandan kalkıyor; odak öbür yerdeki düğmeye geçsin.
  useEffect(() => {
    if (wasDetached.current === detached) return
    wasDetached.current = detached
    ;(detached ? confirmRow : startItem).current?.querySelector('button')?.focus()
  }, [detached])

  const body = (
    <>
      <div className={`${surface}${styles.header}`}>
        <div>
          <h2 className={styles.title}>{copy.title}</h2>
          {summary ?? (accounts.length > 0 && <p className={styles.count}>{copy.count(accounts.length)}</p>)}
        </div>
        {accounts.length > 0 && (
          <Button
            variant="outline"
            icon={balancesHidden ? 'eye' : 'eyeOff'}
            onClick={setBalancesHidden}
          >
            {balancesHidden ? copy.showBalances : copy.hideBalances}
          </Button>
        )}
      </div>

      {state.kind === 'loading' && (
        <div className={`${surface}${styles.accounts}`}>
          <p className="visually-hidden" role="status">
            {copy.loading}
          </p>
          <div className={styles.grid} aria-hidden="true">
            <div className={styles.placeholder} />
            <div className={styles.placeholder} />
            <div className={styles.placeholder} />
          </div>
        </div>
      )}

      {state.kind === 'error' && (
        <StatePanel
          icon="error"
          title={copy.errorTitle}
          isError
          action={<Button onClick={state.onRetry}>{texts.common.retry}</Button>}
        >
          {state.message}
        </StatePanel>
      )}

      {state.kind === 'ready' && (
        <>
          {accounts.length === 0 && (
            <StatePanel icon="wallet" title={copy.emptyTitle}>
              {copy.empty}
            </StatePanel>
          )}
          {(accounts.length > 0 || (newAccount && !detached) || newAccountBlocked) && (
            <div className={`${surface}${styles.accounts}`}>
              {/* oxlint-disable-next-line jsx-a11y/no-noninteractive-tabindex -- yatay kayan şerit klavyeyle de kaydırılabilsin (WCAG 2.1.1) */}
              <ul className={styles.grid} aria-label={copy.listLabel} tabIndex={compact ? 0 : undefined}>
                {accounts.map(({ id, ...account }, index) => {
                  const tone = tones[index % tones.length]
                  const card = <AccountCard {...account} tone={tone} balanceHidden={balancesHidden} />
                  return (
                    <li key={id} className={styles.item}>
                      {accountPath ? (
                        // Detay sayfası kartı aynı renk düzeniyle göstersin diye sıra rengi taşınır.
                        <Link className={styles.link} to={accountPath(id)} state={{ tone }}>
                          {card}
                        </Link>
                      ) : (
                        card
                      )}
                    </li>
                  )
                })}
                {newAccount && !detached && (
                  <li className={styles.newAccount} ref={startItem}>
                    <NewAccountTile {...newAccount} />
                  </li>
                )}
                {!newAccount && newAccountBlocked && (
                  <li className={`${styles.newAccount} ${styles.blocked}`}>
                    <Icon name="info" />
                    <p>{newAccountBlocked}</p>
                  </li>
                )}
              </ul>
            </div>
          )}
          {detached && newAccount && (
            <div className={styles.confirmRow} ref={confirmRow}>
              <NewAccountTile {...newAccount} />
            </div>
          )}
        </>
      )}
    </>
  )
  // Ana sayfada dış yüzey cam; kartlar kendi opak renklerindedir.
  return compact ? (
    <GlassPanel className={`frame ${styles.view} ${styles.compact}`}>{body}</GlassPanel>
  ) : (
    <div className={styles.view}>{body}</div>
  )
}
