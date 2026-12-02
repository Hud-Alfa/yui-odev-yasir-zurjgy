import { useCallback, useEffect, useRef, useState } from 'react'
import { useOutletContext } from 'react-router'
import { type Account, listAccounts, openAccount } from '../api/accounts'
import { getFirstName } from '../api/customers'
import type { NewAccountTileProps } from '../components/NewAccountTile/NewAccountTile'
import { SelectField } from '../components/SelectField/SelectField'
import { type AccountsState, AccountsView } from '../features/accounts/AccountsView/AccountsView'
import { errorMessage } from '../features/errorMessage'
import type { ListState } from '../features/home/balances'
import { Distribution, TotalBalance } from '../features/home/BalanceSummary/BalanceSummary'
import { HomeLayout } from '../features/home/HomeLayout/HomeLayout'
import { readLayout, saveLayout, type Tile, type TileType } from '../features/home/layout'
import { texts } from '../texts'
import styles from './HomeTiles.module.css'
import { MonthSummaryTile, QuickActionsTile, RecentTransactionsTile } from './HomeTiles'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

type ListResult = { kind: 'loading' } | { kind: 'error'; message: string } | { kind: 'ready'; accounts: Account[] }

const accountPath = (id: string) => `/accounts/${encodeURIComponent(id)}`

/** Girişten sonraki ilk sayfa: düzenlenebilir kutular. Seçim ve bakiye gizleme yalnızca bellektedir. */
export function HomePage() {
  const { session, user } = useOutletContext<SignedIn>()
  // getMe, müşteride customerId'yi zorunlu tutar.
  const customerId = user.customerId ?? ''
  const [list, setList] = useState<ListResult>({ kind: 'loading' })
  const [step, setStep] = useState<NewAccountTileProps['step']>('idle')
  const [createError, setCreateError] = useState<string>()
  const [layout, setLayout] = useState<Tile[]>(readLayout)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [hidden, setHidden] = useState(false)
  // Çift tıklama, pending ekrana yansımadan da yakalanır.
  const opening = useRef(false)
  const lastLoad = useRef(0)

  const loadName = useCallback(
    (signal: AbortSignal) => getFirstName(session, customerId, signal),
    [session, customerId],
  )
  // Ad okunamazsa selamlama adsız kalır; sayfanın geri kalanı etkilenmez.
  const [name] = useResource(loadName)

  const load = useCallback(
    (signal?: AbortSignal) => {
      const request = ++lastLoad.current
      return listAccounts(session, customerId, signal).then((result) => {
        // Geç dönen eski istek, yenisinin yazdığı listeyi ezmesin.
        if (request !== lastLoad.current) return
        if (result.ok) setList({ kind: 'ready', accounts: result.data })
        else if (result.error.kind !== 'aborted') setList({ kind: 'error', message: errorMessage(result.error) })
      })
    },
    [session, customerId],
  )

  useEffect(() => {
    const controller = new AbortController()
    void load(controller.signal)
    return () => controller.abort()
  }, [load])

  async function confirm() {
    if (opening.current) return
    opening.current = true
    setStep('pending')
    setCreateError(undefined)
    const result = await openAccount(session, customerId)
    if (!result.ok && result.error.kind === 'aborted') return
    // 4xx'te hesap açılmamıştır; ağ hatası, 5xx ve bozuk cevapta sonuç bilinmez.
    const definite = !result.ok && result.error.kind === 'http' && result.error.status < 500
    // Belirsiz sonuçta önce liste yenilenir; kullanıcı ona bakıp karar verir.
    if (!definite) await load()
    opening.current = false
    if (result.ok) {
      setStep('idle')
      return
    }
    setCreateError(definite ? errorMessage(result.error) : texts.accounts.create.uncertain)
    setStep('confirm')
  }

  const retryList = () => {
    setList({ kind: 'loading' })
    void load()
  }

  const accounts = list.kind === 'ready' ? list.accounts : []
  const selected = accounts.find((account) => account.id === selectedId) ?? accounts[0] ?? null
  const hasAccountsTile = layout.some((tile) => tile.type === 'accounts')
  const listState: ListState =
    list.kind === 'error' ? { kind: 'error', onRetry: hasAccountsTile ? undefined : retryList } : list
  const accountsState: AccountsState = list.kind === 'error' ? { ...list, onRetry: retryList } : list
  const balances = { hidden, onToggle: () => setHidden(!hidden) }
  const tileProps = { session, account: selected, listKind: list.kind, hidden }

  function renderTile(type: TileType) {
    switch (type) {
      case 'accounts':
        return (
          <AccountsView
            state={accountsState}
            accountPath={accountPath}
            balances={balances}
            newAccountBlocked={user.customerStatus === 'Suspended' ? texts.accounts.create.blocked : undefined}
            newAccount={
              user.customerStatus === 'Active'
                ? {
                    step,
                    error: createError,
                    onStart: () => setStep('confirm'),
                    onCancel: () => {
                      setStep('idle')
                      setCreateError(undefined)
                    },
                    onConfirm: confirm,
                  }
                : undefined
            }
          />
        )
      case 'quick':
        return (
          <QuickActionsTile
            userId={user.userId}
            accountId={selected?.status === 'Active' ? selected.id : undefined}
            active={user.customerStatus === 'Active'}
          />
        )
      case 'total':
        return <TotalBalance state={listState} hidden={hidden} />
      case 'distribution':
        return <Distribution state={listState} hidden={hidden} />
      case 'recent':
        return <RecentTransactionsTile {...tileProps} />
      case 'month':
        return <MonthSummaryTile {...tileProps} />
    }
  }

  return (
    <HomeLayout
      tiles={layout}
      onSave={(tiles) => {
        setLayout(tiles)
        return saveLayout(tiles)
      }}
      renderTile={renderTile}
      header={
        <>
          <h1 className={styles.greeting}>{texts.home.greeting(name.kind === 'ready' ? name.data : undefined)}</h1>
          {accounts.length > 1 && (
            <div className={styles.picker}>
              <SelectField
                label={texts.home.account}
                value={selected?.id}
                options={accounts.map((account) => ({
                  value: account.id,
                  label: texts.home.accountNumber(account.accountNumber),
                }))}
                onChange={(event) => setSelectedId(event.target.value)}
              />
            </div>
          )}
        </>
      }
    />
  )
}
