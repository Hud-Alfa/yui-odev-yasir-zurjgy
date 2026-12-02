import { useCallback, useEffect, useRef, useState } from 'react'
import { useOutletContext } from 'react-router'
import { type Account, listAccounts, openAccount } from '../api/accounts'
import type { NewAccountTileProps } from '../components/NewAccountTile/NewAccountTile'
import { type AccountsState, AccountsView } from '../features/accounts/AccountsView/AccountsView'
import { errorMessage } from '../features/errorMessage'
import { texts } from '../texts'
import type { SignedIn } from './ProtectedLayout'

type ListState = { kind: 'loading' } | { kind: 'error'; message: string } | { kind: 'ready'; accounts: Account[] }

export function AccountsPage() {
  const { session, user } = useOutletContext<SignedIn>()
  // getMe, müşteride customerId'yi zorunlu tutar.
  const customerId = user.customerId ?? ''
  const [list, setList] = useState<ListState>({ kind: 'loading' })
  const [step, setStep] = useState<NewAccountTileProps['step']>('idle')
  const [createError, setCreateError] = useState<string>()
  // Çift tıklama, pending ekrana yansımadan da yakalanır.
  const opening = useRef(false)
  const lastLoad = useRef(0)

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

  const state: AccountsState =
    list.kind === 'error'
      ? {
          kind: 'error',
          message: list.message,
          onRetry: () => {
            setList({ kind: 'loading' })
            void load()
          },
        }
      : list

  return (
    <AccountsView
      state={state}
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
}
