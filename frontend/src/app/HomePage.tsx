import { useCallback, useEffect, useRef, useState } from 'react'
import { useOutletContext } from 'react-router'
import { type Account, listAccounts, openAccount } from '../api/accounts'
import { getFirstName } from '../api/customers'
import { Amount } from '../components/Amount/Amount'
import type { NewAccountTileProps } from '../components/NewAccountTile/NewAccountTile'
import { SelectField } from '../components/SelectField/SelectField'
import { type AccountsState, AccountsView } from '../features/accounts/AccountsView/AccountsView'
import { errorMessage } from '../features/errorMessage'
import { summarize } from '../features/home/balances'
import { buildReport, lastMonths, loadTransactions } from '../features/reports/clientReport'
import { texts } from '../texts'
import { FlowPanel, type PanelState, RecentPanel, ShortcutsPanel } from './HomeTiles'
import styles from './HomeTiles.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

type ListResult = { kind: 'loading' } | { kind: 'error'; message: string } | { kind: 'ready'; accounts: Account[] }

const copy = texts.home
const accountPath = (id: string) => `/accounts/${encodeURIComponent(id)}`

/** Sabit panel (K55): özetler varsayılan olarak tüm hesaplarındır, hesap seçimiyle daralır. Seçim yalnızca bellektedir. */
export function HomePage() {
  const { session, user } = useOutletContext<SignedIn>()
  // getMe, müşteride customerId'yi zorunlu tutar.
  const customerId = user.customerId ?? ''
  const [list, setList] = useState<ListResult>({ kind: 'loading' })
  const [step, setStep] = useState<NewAccountTileProps['step']>('idle')
  const [createError, setCreateError] = useState<string>()
  const [scope, setScope] = useState('all')
  const [hidden, setHidden] = useState(false)
  // Aralık sayfa açılınca belirlenir; ay dönerse sayfaya yeniden gelince güncellenir.
  const [range] = useState(() => lastMonths(new Date(), 6))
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

  const accounts = list.kind === 'ready' ? list.accounts : []
  // Hesap açılınca liste yenilenir; işlemler yalnızca kimlikler değişirse yeniden okunur.
  const ids = accounts.map((account) => account.id).join(',')
  const loadFlow = useCallback(
    (signal: AbortSignal) => loadTransactions(session, ids.split(','), range, signal),
    [session, ids, range],
  )
  const [flow, retryFlow] = useResource(ids ? loadFlow : null)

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

  const selected = accounts.find((account) => account.id === scope)
  const scoped = selected ? [selected] : accounts
  const summary = summarize(scoped)
  const accountsState: AccountsState = list.kind === 'error' ? { ...list, onRetry: retryList } : list
  const canOpen = user.customerStatus === 'Active'

  let panel: PanelState
  if (list.kind === 'loading') panel = { kind: 'loading' }
  // Hesap listesinin hatası ve yeniden deneme düğmesi hesaplar kutusundadır.
  else if (list.kind === 'error') panel = { kind: 'error' }
  else if (accounts.length === 0) panel = { kind: 'noAccounts' }
  else if (flow.kind === 'loading') panel = { kind: 'loading' }
  else if (flow.kind === 'error') panel = { kind: 'error', error: flow.error, onRetry: retryFlow }
  else {
    const ownNumbers = new Set(accounts.map((account) => account.accountNumber))
    const report = buildReport(flow.data.byAccount, scoped.map((account) => account.id), ownNumbers, range, 'Monthly')
    panel = report
      ? { kind: 'ready', report, truncated: flow.data.truncated }
      : { kind: 'error', error: { kind: 'invalid' } }
  }

  return (
    // data-layout: kabuk bu sayfada geniş ve yüksek ekranda kendini görünüm alanına sabitler.
    <div className={styles.home} data-layout="fit">
      <div className={styles.header}>
        <div>
          <h1 className={styles.title}>{copy.title}</h1>
          <p className={styles.muted}>{copy.greeting(name.kind === 'ready' ? name.data : undefined)}</p>
        </div>
        {accounts.length > 1 && (
          <div className={styles.picker}>
            <SelectField
              label={copy.scope}
              value={selected?.id ?? 'all'}
              options={[
                { value: 'all', label: copy.allAccounts },
                ...accounts.map((account) => ({ value: account.id, label: copy.accountNumber(account.accountNumber) })),
              ]}
              onChange={(event) => setScope(event.target.value)}
            />
          </div>
        )}
      </div>

      {/* İki sütun ayrı ızgaradır: kısayolların yüksekliği grafiğin satırını büyütmez. Telefonda sıra aynı kalır. */}
      <div className={styles.column}>
        <div className={styles.accounts}>
          <AccountsView
            compact
            state={accountsState}
            accountPath={accountPath}
            balances={{ hidden, onToggle: () => setHidden(!hidden) }}
            summary={
              accounts.length > 0 && (
                <p className={styles.total}>
                  <span className={styles.muted}>{selected ? copy.balance : copy.total}</span>
                  <span className={styles.totalValue}>
                    <Amount value={summary?.total ?? ''} hidden={hidden} />
                  </span>
                </p>
              )
            }
            newAccountBlocked={user.customerStatus === 'Suspended' ? texts.accounts.create.blocked : undefined}
            newAccount={
              canOpen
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
        </div>

        <FlowPanel className={styles.flow} state={panel} hidden={hidden} />
      </div>

      <div className={styles.column}>
        <ShortcutsPanel
          userId={user.userId}
          accountId={selected?.status === 'Active' ? selected.id : undefined}
          active={canOpen}
          onNewAccount={canOpen && list.kind === 'ready' ? () => setStep('confirm') : undefined}
        />

        <RecentPanel
          className={styles.recent}
          state={panel}
          hidden={hidden}
          historyPath={selected ? `/history?account=${encodeURIComponent(selected.id)}` : '/history'}
        />
      </div>
    </div>
  )
}
