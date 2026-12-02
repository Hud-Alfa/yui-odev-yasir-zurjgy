import { useCallback, useEffect, useRef, useState } from 'react'
import type { ApiError } from '../api/client'
import { type AccountTransaction, type HistoryQuery, listTransactions } from '../api/transactions'
import { Alert } from '../components/Alert/Alert'
import { Button } from '../components/Button/Button'
import type { FieldErrors } from '../features/auth/authValues'
import { errorMessage } from '../features/errorMessage'
import { filterFields, type FilterValues, toQuery } from '../features/history/filters'
import { HistoryFilters } from '../features/history/HistoryFilters/HistoryFilters'
import { TransactionList } from '../features/history/TransactionList/TransactionList'
import type { Session } from '../storage/session'
import { texts } from '../texts'
import styles from './AccountPages.module.css'
import { useResource } from './useResource'

const copy = texts.history
const pageSize = 20

interface More {
  /** Hangi ilk sayfanın devamı olduğu; filtre değişince eşleşmez ve düşer. */
  load: unknown
  items: AccountTransaction[]
  nextCursor?: string
  pending: boolean
  error?: ApiError
}

/** Bir hesabın işlemleri: filtreler, cursor ile "Daha fazla yükle". */
export function AccountHistory({ session, accountId }: { session: Session; accountId: string }) {
  const [query, setQuery] = useState<HistoryQuery>({ sort: '-createdAt' })
  const [clientErrors, setClientErrors] = useState<FieldErrors<FilterValues>>({})
  const [more, setMore] = useState<More | null>(null)
  const [announcement, setAnnouncement] = useState('')
  const list = useRef<HTMLUListElement>(null)
  const focusIndex = useRef<number | null>(null)

  const load = useCallback(
    (signal: AbortSignal) => listTransactions(session, accountId, query, { limit: pageSize, signal }),
    [session, accountId, query],
  )
  const [first, retry] = useResource(load)
  const latest = useRef(load)
  useEffect(() => {
    latest.current = load
  }, [load])

  const extra = more?.load === load ? more : null
  const items = first.kind === 'ready' ? [...first.data.items, ...(extra?.items ?? [])] : []
  const nextCursor = extra ? extra.nextCursor : first.kind === 'ready' ? first.data.nextCursor : undefined

  useEffect(() => {
    if (focusIndex.current === null) return
    list.current?.querySelectorAll('a')[focusIndex.current]?.focus()
    focusIndex.current = null
  }, [items.length])

  async function loadMore() {
    if (!nextCursor || extra?.pending) return
    const startedWith = load
    const before = extra?.items ?? []
    setMore({ load, items: before, nextCursor, pending: true })
    const result = await listTransactions(session, accountId, query, { cursor: nextCursor, limit: pageSize })
    // Bu arada filtre değiştiyse eski sayfanın devamı yeni listeye eklenmez.
    if (latest.current !== startedWith || (!result.ok && result.error.kind === 'aborted')) return
    if (result.ok) {
      focusIndex.current = items.length
      setMore({ load, items: [...before, ...result.data.items], nextCursor: result.data.nextCursor, pending: false })
      setAnnouncement(copy.loaded(result.data.items.length))
    } else {
      setMore({ load, items: before, nextCursor, pending: false, error: result.error })
    }
  }

  function apply(values: FilterValues) {
    const result = toQuery(values)
    if ('errors' in result) {
      setClientErrors(result.errors)
      return
    }
    setClientErrors({})
    setAnnouncement('')
    setQuery(result.query)
  }

  // Sunucunun doğrulama hatası, adı aynı olan filtre alanına bağlanır.
  const serverErrors: FieldErrors<FilterValues> = {}
  if (first.kind === 'error' && first.error.kind === 'http' && first.error.code === 'VALIDATION_FAILED') {
    for (const name of first.error.fields) {
      if (filterFields.includes(name as keyof FilterValues)) serverErrors[name as keyof FilterValues] = copy.filters.check
    }
  }

  return (
    <section className={`surface ${styles.section}`} aria-labelledby="history-title">
      <h2 className={styles.sectionTitle} id="history-title">
        {copy.title}
      </h2>
      <HistoryFilters errors={{ ...serverErrors, ...clientErrors }} onApply={apply} />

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
          {/* Doğrulama hatasında tekrar aynı cevabı alır; alanı düzeltmek gerekir. */}
          {Object.keys(serverErrors).length === 0 && <Button onClick={retry}>{texts.common.retry}</Button>}
        </div>
      )}

      {first.kind === 'ready' && items.length === 0 && (
        <div>
          <h3 className={styles.emptyTitle}>{copy.emptyTitle}</h3>
          <p className={styles.muted}>{copy.empty}</p>
        </div>
      )}

      {items.length > 0 && <TransactionList items={items} listRef={list} />}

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
    </section>
  )
}
