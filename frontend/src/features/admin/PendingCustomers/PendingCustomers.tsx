import { type FormEvent, useRef, useState } from 'react'
import { decideCustomer, type PendingCustomer } from '../../../api/customers'
import { Alert } from '../../../components/Alert/Alert'
import { Button } from '../../../components/Button/Button'
import { StatePanel } from '../../../components/StatePanel/StatePanel'
import { TextField } from '../../../components/TextField/TextField'
import type { Session } from '../../../storage/session'
import { texts } from '../../../texts'
import { formatDateTime } from '../../dates'
import { errorMessage } from '../../errorMessage'
import styles from './PendingCustomers.module.css'

const copy = texts.admin

interface PendingCustomersProps {
  session: Session
  items: PendingCustomer[]
}

// Ret formu açılınca odak gerekçe alanına geçer; sabit fonksiyon olduğu için yalnızca ilk bağlanışta çalışır.
const focusOnMount = (node: HTMLInputElement | null) => node?.focus()

type Busy = { id: string; action: 'approve' | 'reject' } | null

export function PendingCustomers({ session, items }: PendingCustomersProps) {
  const [done, setDone] = useState<ReadonlySet<string>>(new Set())
  // Aynı anda tek istek: çift tıklama ve iki satıra art arda basma aynı korumaya takılır.
  const [busy, setBusy] = useState<Busy>(null)
  const inFlight = useRef(false)
  const [rejecting, setRejecting] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState<string>()
  const [notice, setNotice] = useState<{ tone: 'success' | 'error'; text: string } | null>(null)

  const visible = items.filter((item) => !done.has(item.id))

  async function decide(customer: PendingCustomer, decision: Parameters<typeof decideCustomer>[2]) {
    if (inFlight.current) return
    inFlight.current = true
    const name = `${customer.firstName} ${customer.lastName}`
    setBusy({ id: customer.id, action: decision.approve ? 'approve' : 'reject' })
    setNotice(null)
    const result = await decideCustomer(session, customer.id, decision)
    inFlight.current = false
    setBusy(null)
    if (result.ok) {
      setDone((current) => new Set(current).add(customer.id))
      setRejecting(null)
      setNotice({ tone: 'success', text: (decision.approve ? copy.approved : copy.rejected)(name) })
      return
    }
    const { error } = result
    if (error.kind === 'aborted') return
    if (error.kind === 'http' && error.code === 'EMAIL_NOT_VERIFIED') {
      setNotice({ tone: 'error', text: copy.emailNotVerified(name) })
    } else if (error.kind === 'http' && (error.code === 'INVALID_STATE_TRANSITION' || error.status === 404)) {
      // Müşteri artık onay beklemiyor (başka yönetici karar verdi); satır düşer, yeniden okumaya gerek yok.
      setDone((current) => new Set(current).add(customer.id))
      setRejecting(null)
      setNotice({ tone: 'error', text: copy.changed(name) })
    } else {
      setNotice({ tone: 'error', text: errorMessage(error) })
    }
  }

  function submitReject(event: FormEvent<HTMLFormElement>, customer: PendingCustomer) {
    event.preventDefault()
    const trimmed = reason.trim()
    if (!trimmed) {
      setReasonError(copy.reasonRequired)
      return
    }
    void decide(customer, { approve: false, reason: trimmed })
  }

  function openReject(id: string) {
    setRejecting(id)
    setReason('')
    setReasonError(undefined)
  }

  return (
    <>
      {notice && <Alert tone={notice.tone}>{notice.text}</Alert>}
      {visible.length === 0 ? (
        <StatePanel icon="info" title={copy.emptyTitle}>
          {copy.emptyText}
        </StatePanel>
      ) : (
        <ul className={`surface ${styles.list}`} aria-label={copy.title}>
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
                  </span>
                </div>
                {rejecting === customer.id ? (
                  <form className={styles.reject} onSubmit={(event) => submitReject(event, customer)} noValidate>
                    <TextField
                      label={copy.reason}
                      hint={copy.reasonHint}
                      error={reasonError}
                      value={reason}
                      maxLength={500}
                      autoComplete="off"
                      ref={focusOnMount}
                      onChange={(event) => setReason(event.target.value)}
                    />
                    <div className={styles.actions}>
                      <Button type="submit" pendingLabel={pending === 'reject' && copy.rejecting}>
                        {copy.confirmReject}
                      </Button>
                      <Button variant="outline" onClick={() => setRejecting(null)} disabled={pending !== null}>
                        {texts.common.cancel}
                      </Button>
                    </div>
                  </form>
                ) : (
                  <div className={styles.actions}>
                    <Button
                      aria-label={pending ? undefined : copy.approveLabel(name)}
                      pendingLabel={pending === 'approve' && copy.approving}
                      onClick={() => void decide(customer, { approve: true })}
                    >
                      {copy.approve}
                    </Button>
                    <Button variant="outline" aria-label={copy.rejectLabel(name)} onClick={() => openReject(customer.id)}>
                      {copy.reject}
                    </Button>
                  </div>
                )}
              </li>
            )
          })}
        </ul>
      )}
    </>
  )
}
