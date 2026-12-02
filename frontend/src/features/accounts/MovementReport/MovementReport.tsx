import { type FormEvent, useCallback, useEffect, useId, useRef, useState } from 'react'
import type { ApiError } from '../../../api/client'
import { listMovements } from '../../../api/reports'
import type { AccountTransaction } from '../../../api/transactions'
import { useResource } from '../../../app/useResource'
import { Alert } from '../../../components/Alert/Alert'
import { Amount } from '../../../components/Amount/Amount'
import { Button } from '../../../components/Button/Button'
import { TextField } from '../../../components/TextField/TextField'
import type { Session } from '../../../storage/session'
import { texts } from '../../../texts'
import { type DayRange, type RangeErrors, rangeErrors, thisMonth, toApiRange } from '../../dayRange'
import { errorMessage } from '../../errorMessage'
import filterStyles from '../../history/HistoryFilters/HistoryFilters.module.css'
import { TransactionList } from '../../history/TransactionList/TransactionList'
import styles from './MovementReport.module.css'

const copy = texts.movements
const pageSize = 20

interface More {
  /** Hangi ilk sayfanın devamı olduğu; aralık değişince eşleşmez ve düşer. */
  load: unknown
  items: AccountTransaction[]
  nextCursor?: string
  pending: boolean
  error?: ApiError
}

function MovementBody({ session, accountId, id }: { session: Session; accountId: string; id: string }) {
  const [form, setForm] = useState(() => thisMonth())
  const [range, setRange] = useState<DayRange>(form)
  const [errors, setErrors] = useState<RangeErrors>({})
  const [more, setMore] = useState<More | null>(null)
  const [announcement, setAnnouncement] = useState('')

  const load = useCallback(
    (signal: AbortSignal) => listMovements(session, accountId, toApiRange(range), { limit: pageSize, signal }),
    [session, accountId, range],
  )
  const [first, retry] = useResource(load)
  const latest = useRef(load)
  useEffect(() => {
    latest.current = load
  }, [load])

  const extra = more?.load === load ? more : null
  const items = first.kind === 'ready' ? [...first.data.items, ...(extra?.items ?? [])] : []
  const nextCursor = extra ? extra.nextCursor : first.kind === 'ready' ? first.data.nextCursor : undefined

  async function loadMore() {
    if (!nextCursor || extra?.pending) return
    const startedWith = load
    const before = extra?.items ?? []
    setMore({ load, items: before, nextCursor, pending: true })
    const result = await listMovements(session, accountId, toApiRange(range), { cursor: nextCursor, limit: pageSize })
    // Bu arada aralık değiştiyse eski sayfanın devamı yeni listeye eklenmez.
    if (latest.current !== startedWith || (!result.ok && result.error.kind === 'aborted')) return
    if (result.ok) {
      setMore({ load, items: [...before, ...result.data.items], nextCursor: result.data.nextCursor, pending: false })
      setAnnouncement(copy.loaded(result.data.items.length))
    } else {
      setMore({ load, items: before, nextCursor, pending: false, error: result.error })
    }
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    const found = rangeErrors(form)
    setErrors(found)
    if (Object.keys(found).length > 0) return
    setAnnouncement('')
    setRange({ ...form })
  }

  const field = (name: keyof DayRange) => ({
    value: form[name],
    error: errors[name],
    onChange: (event: { target: { value: string } }) =>
      setForm((current) => ({ ...current, [name]: event.target.value })),
  })

  return (
    <div className={styles.section} id={id}>
      <p className={styles.muted}>{copy.note}</p>
      <form className={filterStyles.form} aria-label={copy.form} noValidate onSubmit={submit}>
        <div className={filterStyles.fields}>
          <TextField label={texts.reports.from} type="date" {...field('from')} />
          <TextField label={texts.reports.to} type="date" {...field('to')} />
        </div>
        <div className={filterStyles.actions}>
          <Button type="submit" variant="outline" icon="check">
            {copy.apply}
          </Button>
        </div>
      </form>

      {first.kind === 'loading' && (
        <p className={styles.muted} role="status">
          {copy.loading}
        </p>
      )}

      {first.kind === 'error' && (
        <div className={styles.problem}>
          <Alert tone="error">
            <strong>{copy.errorTitle}</strong> {errorMessage(first.error)}
          </Alert>
          <Button onClick={retry}>{texts.common.retry}</Button>
        </div>
      )}

      {first.kind === 'ready' && (
        <>
          <dl className={styles.totals}>
            <div>
              <dt>{copy.opening}</dt>
              <dd>
                <Amount value={first.data.openingBalance} hidden={false} />
              </dd>
            </div>
            <div>
              <dt>{copy.in}</dt>
              <dd className={styles.in}>
                <Amount value={first.data.in} hidden={false} />
              </dd>
            </div>
            <div>
              <dt>{copy.out}</dt>
              <dd>
                <Amount value={first.data.out} hidden={false} />
              </dd>
            </div>
            <div>
              <dt>{copy.closing}</dt>
              <dd>
                <Amount value={first.data.closingBalance} hidden={false} />
              </dd>
            </div>
          </dl>
          {items.length === 0 ? (
            <p className={styles.muted}>{copy.empty}</p>
          ) : (
            <TransactionList items={items} label={copy.listLabel} />
          )}
        </>
      )}

      {extra?.error && <Alert tone="error">{errorMessage(extra.error)}</Alert>}
      {first.kind === 'ready' && nextCursor && (
        <div>
          <Button variant="outline" pendingLabel={extra?.pending && copy.loadingMore} onClick={loadMore}>
            {copy.loadMore}
          </Button>
        </div>
      )}
      <p className="visually-hidden" aria-live="polite">
        {announcement}
      </p>
    </div>
  )
}

/** Endpoint 32: seçilen günlerin açılış/kapanış bakiyesi, toplamları ve cursor ile sayfalı hareketleri. */
export function MovementReport({ session, accountId }: { session: Session; accountId: string }) {
  // İstek yalnızca açılınca gider; sayfa açılışında hesap ve geçmiş için fazladan çağrı olmaz.
  const [open, setOpen] = useState(false)
  const id = useId()
  return (
    <section className={`surface ${styles.section}`} aria-labelledby="movements-title">
      <div className={styles.head}>
        <h2 className={styles.title} id="movements-title">
          {copy.title}
        </h2>
        <Button
          variant="outline"
          icon={open ? 'chevronUp' : 'chevronDown'}
          aria-expanded={open}
          aria-controls={open ? id : undefined}
          onClick={() => setOpen(!open)}
        >
          {open ? copy.hide : copy.show}
        </Button>
      </div>
      {open && <MovementBody session={session} accountId={accountId} id={id} />}
    </section>
  )
}
