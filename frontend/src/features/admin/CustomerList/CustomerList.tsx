import { type FormEvent, useId, useRef, useState } from 'react'
import { type CustomerAction, type CustomerRow, type CustomerStatus, changeCustomerStatus } from '../../../api/customers'
import { Alert } from '../../../components/Alert/Alert'
import { Button } from '../../../components/Button/Button'
import { StatePanel } from '../../../components/StatePanel/StatePanel'
import { TextField } from '../../../components/TextField/TextField'
import type { Session } from '../../../storage/session'
import { texts } from '../../../texts'
import { formatDateTime } from '../../dates'
import { errorMessage } from '../../errorMessage'
import { CustomerAccounts } from '../CustomerAccounts/CustomerAccounts'
import styles from './CustomerList.module.css'

const copy = texts.admin
type ReasonAction = keyof typeof copy.actions

// API'nin her durumda izin verdiği gerekçeli geçiş; reddedilen kayıt için işlem yok.
const reasonActions: Record<CustomerStatus, ReasonAction | null> = {
  PendingApproval: 'reject',
  Active: 'suspend',
  Suspended: 'reactivate',
  Rejected: null,
}

interface CustomerListProps {
  session: Session
  status: CustomerStatus
  items: CustomerRow[]
  /** Görünen liste boşalınca çağrılır; yalnızca sunucuda kalan kayıt varsa verilir. */
  onExhausted?: () => void
}

// Gerekçe formu açılınca odak alana geçer; sabit fonksiyon olduğu için yalnızca ilk bağlanışta çalışır.
const focusOnMount = (node: HTMLInputElement | null) => node?.focus()

type Busy = { id: string; action: CustomerAction } | null

export function CustomerList({ session, status, items, onExhausted }: CustomerListProps) {
  const [done, setDone] = useState<ReadonlySet<string>>(new Set())
  // Aynı anda tek istek: çift tıklama ve iki satıra art arda basma aynı korumaya takılır.
  const [busy, setBusy] = useState<Busy>(null)
  const inFlight = useRef(false)
  const [open, setOpen] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState<string>()
  const [notice, setNotice] = useState<{ tone: 'success' | 'error'; text: string } | null>(null)
  const [expanded, setExpanded] = useState<string | null>(null)
  const panelId = useId()

  const visible = items.filter((item) => !done.has(item.id))
  const reasonAction = reasonActions[status]
  const canApprove = status === 'PendingApproval'
  // Hesabı olabilen müşteriler; bekleyen ve reddedilen kayıt hesap açamaz.
  const hasAccounts = status === 'Active' || status === 'Suspended'

  function drop(id: string) {
    setDone((current) => new Set(current).add(id))
    setOpen(null)
    // Görünen son satır da gittiyse sunucuda kalan sonraki kayıtlar yüklenir.
    if (onExhausted && visible.length === 1 && visible[0].id === id) onExhausted()
  }

  async function run(customer: CustomerRow, action: CustomerAction, text?: string) {
    if (inFlight.current) return
    inFlight.current = true
    const name = `${customer.firstName} ${customer.lastName}`
    setBusy({ id: customer.id, action })
    setNotice(null)
    const result = await changeCustomerStatus(session, customer.id, action, text)
    inFlight.current = false
    setBusy(null)
    if (result.ok) {
      drop(customer.id)
      setNotice({ tone: 'success', text: action === 'approve' ? copy.approved(name) : copy.actions[action].done(name) })
      return
    }
    const { error } = result
    if (error.kind === 'aborted') return
    if (error.kind === 'http' && error.code === 'EMAIL_NOT_VERIFIED') {
      setNotice({ tone: 'error', text: copy.emailNotVerified(name) })
    } else if (error.kind === 'http' && (error.code === 'INVALID_STATE_TRANSITION' || error.status === 404)) {
      // Müşteri artık bu durumda değil (başka yönetici karar verdi); satır düşer, yeniden okumaya gerek yok.
      drop(customer.id)
      setNotice({ tone: 'error', text: copy.changed(name) })
    } else {
      setNotice({ tone: 'error', text: errorMessage(error) })
    }
  }

  function submitReason(event: FormEvent<HTMLFormElement>, customer: CustomerRow, action: ReasonAction) {
    event.preventDefault()
    const trimmed = reason.trim()
    if (!trimmed) {
      setReasonError(copy.reasonRequired)
      return
    }
    void run(customer, action, trimmed)
  }

  function openForm(id: string) {
    setOpen(id)
    setReason('')
    setReasonError(undefined)
  }

  return (
    <>
      {notice && <Alert tone={notice.tone}>{notice.text}</Alert>}
      {visible.length === 0 ? (
        <StatePanel icon="info" title={copy.empty[status]}>
          {copy.emptyText}
        </StatePanel>
      ) : (
        <ul className={`surface ${styles.list}`} aria-label={copy.list[status]}>
          {visible.map((customer) => {
            const name = `${customer.firstName} ${customer.lastName}`
            const pending = busy?.id === customer.id ? busy.action : null
            return (
              <li key={customer.id} className={styles.row}>
                <div className={styles.main}>
                  <span className={styles.name}>{name}</span>
                  <span className={styles.meta}>{customer.email}</span>
                  <span className={styles.meta}>
                    {copy.registered} <time dateTime={customer.createdAt}>{formatDateTime(customer.createdAt)}</time>
                    <span aria-hidden="true"> · </span>
                    <span className={styles.status}>{copy.status[customer.status]}</span>
                  </span>
                </div>
                {reasonAction && open === customer.id ? (
                  <form
                    className={styles.reason}
                    onSubmit={(event) => submitReason(event, customer, reasonAction)}
                    noValidate
                  >
                    <TextField
                      label={copy.actions[reasonAction].reason}
                      hint={copy.actions[reasonAction].hint}
                      error={reasonError}
                      value={reason}
                      maxLength={500}
                      autoComplete="off"
                      ref={focusOnMount}
                      onChange={(event) => setReason(event.target.value)}
                    />
                    <div className={styles.actions}>
                      <Button type="submit" pendingLabel={pending === reasonAction && copy.actions[reasonAction].pending}>
                        {copy.actions[reasonAction].confirm}
                      </Button>
                      <Button variant="outline" onClick={() => setOpen(null)} disabled={pending !== null}>
                        {texts.common.cancel}
                      </Button>
                    </div>
                  </form>
                ) : (
                  (canApprove || reasonAction) && (
                    <div className={styles.actions}>
                      {hasAccounts && (
                        <Button
                          variant="outline"
                          aria-label={copy.accounts.toggleLabel(name)}
                          aria-expanded={expanded === customer.id}
                          aria-controls={expanded === customer.id ? `${panelId}-${customer.id}` : undefined}
                          onClick={() => setExpanded(expanded === customer.id ? null : customer.id)}
                        >
                          {copy.accounts.toggle}
                        </Button>
                      )}
                      {canApprove && (
                        <Button
                          aria-label={pending ? undefined : copy.approveLabel(name)}
                          pendingLabel={pending === 'approve' && copy.approving}
                          onClick={() => void run(customer, 'approve')}
                        >
                          {copy.approve}
                        </Button>
                      )}
                      {reasonAction && (
                        <Button
                          variant="outline"
                          aria-label={copy.actions[reasonAction].label(name)}
                          onClick={() => openForm(customer.id)}
                        >
                          {copy.actions[reasonAction].button}
                        </Button>
                      )}
                    </div>
                  )
                )}
                {expanded === customer.id && (
                  <CustomerAccounts
                    session={session}
                    customerId={customer.id}
                    name={name}
                    id={`${panelId}-${customer.id}`}
                  />
                )}
              </li>
            )
          })}
        </ul>
      )}
    </>
  )
}
