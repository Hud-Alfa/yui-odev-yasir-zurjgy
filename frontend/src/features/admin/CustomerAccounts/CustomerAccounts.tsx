import { type FormEvent, useCallback, useRef, useState } from 'react'
import { type Account, changeAccountStatus, listAccounts } from '../../../api/accounts'
import { useResource } from '../../../app/useResource'
import { formatAmount } from '../../../components/Amount/formatAmount'
import { Alert } from '../../../components/Alert/Alert'
import { Button } from '../../../components/Button/Button'
import { TextField } from '../../../components/TextField/TextField'
import type { Session } from '../../../storage/session'
import { texts } from '../../../texts'
import { errorMessage } from '../../errorMessage'
import styles from './CustomerAccounts.module.css'

const copy = texts.admin.accounts
type Target = keyof typeof copy.to

const focusOnMount = (node: HTMLInputElement | null) => node?.focus()

interface CustomerAccountsProps {
  session: Session
  customerId: string
  name: string
  id: string
}

/** Endpoint 17 ile müşterinin hesapları, endpoint 19 ile gerekçeli aktif/pasif geçişi. */
export function CustomerAccounts({ session, customerId, name, id }: CustomerAccountsProps) {
  const load = useCallback((signal: AbortSignal) => listAccounts(session, customerId, signal), [session, customerId])
  const [accounts, reload] = useResource(load)
  // Sunucunun döndürdüğü yeni hâl; liste yeniden okunmadan satır güncellenir.
  const [changed, setChanged] = useState<ReadonlyMap<string, Account>>(new Map())
  const [open, setOpen] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState<string>()
  const [pending, setPending] = useState(false)
  const inFlight = useRef(false)
  const [notice, setNotice] = useState<{ tone: 'success' | 'error'; text: string } | null>(null)

  async function submit(event: FormEvent<HTMLFormElement>, account: Account, target: Target) {
    event.preventDefault()
    const trimmed = reason.trim()
    if (!trimmed) {
      setReasonError(copy.reasonRequired)
      return
    }
    if (inFlight.current) return
    inFlight.current = true
    setPending(true)
    setNotice(null)
    const result = await changeAccountStatus(session, account.id, target, trimmed)
    inFlight.current = false
    setPending(false)
    if (result.ok) {
      setChanged((current) => new Map(current).set(account.id, result.data))
      setOpen(null)
      setNotice({ tone: 'success', text: copy.to[target].done(account.accountNumber) })
      return
    }
    if (result.error.kind === 'aborted') return
    if (result.error.kind === 'http' && result.error.code === 'INVALID_STATE_TRANSITION') {
      // Başka bir yönetici değiştirdi ya da hesap kapandı; güncel liste okunur.
      setOpen(null)
      setChanged(new Map())
      setNotice({ tone: 'error', text: copy.changed })
      reload()
      return
    }
    setNotice({ tone: 'error', text: errorMessage(result.error) })
  }

  function openForm(accountId: string) {
    setOpen(accountId)
    setReason('')
    setReasonError(undefined)
    setNotice(null)
  }

  return (
    <div className={styles.panel} id={id}>
      {notice && <Alert tone={notice.tone}>{notice.text}</Alert>}
      {accounts.kind === 'loading' && (
        <p className={styles.muted} role="status">
          {copy.loading}
        </p>
      )}
      {accounts.kind === 'error' && (
        <div className={styles.problem}>
          <Alert tone="error">
            <strong>{copy.loadError}</strong> {errorMessage(accounts.error)}
          </Alert>
          <Button variant="outline" onClick={reload}>
            {texts.common.retry}
          </Button>
        </div>
      )}
      {accounts.kind === 'ready' && accounts.data.length === 0 && <p className={styles.muted}>{copy.empty}</p>}
      {accounts.kind === 'ready' && accounts.data.length > 0 && (
        <ul className={styles.list} aria-label={copy.list(name)}>
          {accounts.data.map((listed) => {
            const account = changed.get(listed.id) ?? listed
            const target: Target | null =
              account.status === 'Active' ? 'Passive' : account.status === 'Passive' ? 'Active' : null
            return (
              <li key={account.id} className={styles.row}>
                <div className={styles.main}>
                  <span className={styles.number}>{account.accountNumber}</span>
                  <span className={styles.meta}>
                    {copy.balance} {formatAmount(account.balance) ?? account.balance}
                    <span aria-hidden="true"> · </span>
                    <span className={styles.status}>{texts.accounts.status[account.status]}</span>
                  </span>
                </div>
                {target && open === account.id ? (
                  <form className={styles.reason} noValidate onSubmit={(event) => void submit(event, account, target)}>
                    <TextField
                      label={copy.to[target].reason}
                      hint={copy.to[target].hint}
                      error={reasonError}
                      value={reason}
                      maxLength={500}
                      autoComplete="off"
                      ref={focusOnMount}
                      onChange={(event) => setReason(event.target.value)}
                    />
                    <div className={styles.actions}>
                      <Button type="submit" pendingLabel={pending && copy.to[target].pending}>
                        {copy.to[target].confirm}
                      </Button>
                      <Button variant="outline" onClick={() => setOpen(null)} disabled={pending}>
                        {texts.common.cancel}
                      </Button>
                    </div>
                  </form>
                ) : (
                  target && (
                    <Button
                      variant="outline"
                      aria-label={copy.to[target].label(account.accountNumber)}
                      disabled={pending}
                      onClick={() => openForm(account.id)}
                    >
                      {copy.to[target].button}
                    </Button>
                  )
                )}
              </li>
            )
          })}
        </ul>
      )}
    </div>
  )
}
