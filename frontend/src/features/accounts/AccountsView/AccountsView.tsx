import { useState } from 'react'
import { AccountCard, type CardTone } from '../../../components/AccountCard/AccountCard'
import { Button } from '../../../components/Button/Button'
import { NewAccountTile, type NewAccountTileProps } from '../../../components/NewAccountTile/NewAccountTile'
import { StatePanel } from '../../../components/StatePanel/StatePanel'
import type { AccountStatus } from '../../../components/StatusBadge/StatusBadge'
import { texts } from '../../../texts'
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
}

const tones: CardTone[] = ['bottle', 'forest', 'pebble']

export function AccountsView({ state, newAccount }: AccountsViewProps) {
  const copy = texts.accounts
  const [balancesHidden, setBalancesHidden] = useState(false)
  const accounts = state.kind === 'ready' ? state.accounts : []

  return (
    <div className={styles.view}>
      <div className={`surface ${styles.header}`}>
        <div>
          <h1 className={styles.title}>{copy.title}</h1>
          {accounts.length > 0 && <p className={styles.count}>{copy.count(accounts.length)}</p>}
        </div>
        {accounts.length > 0 && (
          <Button
            variant="outline"
            icon={balancesHidden ? 'eye' : 'eyeOff'}
            onClick={() => setBalancesHidden(!balancesHidden)}
          >
            {balancesHidden ? copy.showBalances : copy.hideBalances}
          </Button>
        )}
      </div>

      {state.kind === 'loading' && (
        <div className={`surface ${styles.accounts}`}>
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
          {(accounts.length > 0 || newAccount) && (
            <div className={`surface ${styles.accounts}`}>
              <ul className={styles.grid} aria-label={copy.listLabel}>
                {accounts.map(({ id, ...account }, index) => (
                  <li key={id} className={styles.item}>
                    <AccountCard
                      {...account}
                      tone={tones[index % tones.length]}
                      balanceHidden={balancesHidden}
                    />
                  </li>
                ))}
                {newAccount && (
                  <li className={styles.newAccount}>
                    <NewAccountTile {...newAccount} />
                  </li>
                )}
              </ul>
            </div>
          )}
        </>
      )}
    </div>
  )
}
