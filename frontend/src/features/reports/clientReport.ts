import type { ApiError, ApiResult } from '../../api/client'
import type { Granularity } from '../../api/reports'
import { type AccountTransaction, listTransactions, type TransactionStatus } from '../../api/transactions'
import type { Session } from '../../storage/session'
import { dayStart, istanbulDay, monthRange, nextDay } from '../dates'
import type { DayRange } from '../dayRange'
import { fromKurus, toKurus } from '../money'

// Müşterinin toplu rapor ucu yok (34-36 yalnızca admin); toplamlar endpoint 30'un sayfalarından tarayıcıda çıkar.
const pageLimit = 100
/** Hesap başına okunan en çok işlem; aşılırsa rapor eksik olduğunu söyler. */
export const maxPerAccount = 500
export const maxParallel = 3

export interface LoadedTransactions {
  byAccount: Record<string, AccountTransaction[]>
  /** Bir hesapta sınır aşıldı; en eski işlemler rapora girmedi. */
  truncated: boolean
}

/** Yeniden eskiye okunur; sınır aşılırsa en eski işlemler dışarıda kalır, son işlemler eksiksizdir. */
export async function loadTransactions(
  session: Session,
  accountIds: string[],
  range: DayRange,
  signal?: AbortSignal,
): Promise<ApiResult<LoadedTransactions>> {
  const query = { from: dayStart(range.from), to: dayStart(nextDay(range.to)), sort: '-createdAt' as const }
  // İlk hatada kalan istekler boşuna sürmesin diye iç sinyal; dış iptal de buna bağlanır.
  const controller = new AbortController()
  const abort = () => controller.abort()
  if (signal?.aborted) abort()
  signal?.addEventListener('abort', abort)
  const data: LoadedTransactions = { byAccount: {}, truncated: false }
  let failure: { ok: false; error: ApiError } | undefined
  let next = 0

  const worker = async () => {
    while (next < accountIds.length && !failure) {
      const id = accountIds[next++]
      const items: AccountTransaction[] = []
      let cursor: string | undefined
      do {
        const page = await listTransactions(session, id, query, { cursor, limit: pageLimit, signal: controller.signal })
        if (!page.ok) {
          failure ??= page
          abort()
          return
        }
        items.push(...page.data.items)
        cursor = page.data.nextCursor
      } while (cursor && items.length < maxPerAccount)
      data.byAccount[id] = items
      // Sınırda durulduysa ve sunucu devam sayfası verdiyse eksiktir.
      data.truncated ||= cursor !== undefined
    }
  }

  try {
    // Aynı anda en çok 3 hesap: çok hesaplı müşteride sunucuya istek yağmuru olmasın.
    await Promise.all(Array.from({ length: Math.min(maxParallel, accountIds.length) }, worker))
  } finally {
    signal?.removeEventListener('abort', abort)
  }
  return failure ?? { ok: true, data }
}

/** Günün ait olduğu dönemin ilk günü; hafta pazartesi başlar. */
export function periodStart(day: string, granularity: Granularity): string {
  if (granularity === 'Daily') return day
  if (granularity === 'Monthly') return `${day.slice(0, 7)}-01`
  const date = new Date(`${day}T00:00:00Z`)
  date.setUTCDate(date.getUTCDate() - ((date.getUTCDay() + 6) % 7))
  return date.toISOString().slice(0, 10)
}

/** Aralıktaki bütün dönemler, boş olanlar dahil; grafik boşluk bırakmasın diye. */
export function periodStarts(range: DayRange, granularity: Granularity): string[] {
  const starts: string[] = []
  for (let day = range.from; day <= range.to; day = nextDay(day)) {
    const start = periodStart(day, granularity)
    if (starts.at(-1) !== start) starts.push(start)
  }
  return starts
}

/** Son n ay: n-1 ay önceki ayın ilk gününden bugüne (İstanbul). */
export function lastMonths(now: Date, n: number): DayRange {
  const { from } = monthRange(now)
  const [year, month] = from.split('-').map(Number)
  const index = year * 12 + (month - 1) - (n - 1)
  const start = `${Math.floor(index / 12)}-${String((index % 12) + 1).padStart(2, '0')}-01`
  return { from: start, to: istanbulDay(now) }
}

export interface Period {
  periodStart: string
  in: string
  out: string
  /** Başarılı işlem sayısı. */
  count: number
}

export interface ClientReport {
  in: string
  out: string
  /** Kendi hesapları arasındaki başarılı transferler. */
  internal: string
  periods: Period[]
  stats: Record<TransactionStatus, number>
  /** Kapsamdaki en yeni 5 işlem. */
  recent: AccountTransaction[]
}

/**
 * scope: raporlanan hesap kimlikleri; ownNumbers: müşterinin bütün hesap numaraları (API kendi hesabını maskesiz döner).
 * Birden çok hesapta kendi hesapları arası transfer giriş/çıkış sayılmaz, "hesaplar arası" olarak bir kez yazılır.
 * Tek hesapta o hesabın gerçek giriş/çıkışıdır. Bozuk tutar varsa null.
 */
export function buildReport(
  byAccount: Record<string, AccountTransaction[]>,
  scope: string[],
  ownNumbers: ReadonlySet<string>,
  range: DayRange,
  granularity: Granularity,
): ClientReport | null {
  const combined = scope.length > 1
  const buckets = new Map(
    periodStarts(range, granularity).map((start) => [start, { in: 0n, out: 0n, count: 0 }]),
  )
  const totals = { in: 0n, out: 0n, internal: 0n }
  const stats: Record<TransactionStatus, number> = { Pending: 0, Succeeded: 0, Failed: 0 }
  const seen = new Set<string>()
  const unique: AccountTransaction[] = []

  for (const id of scope) {
    for (const item of byAccount[id] ?? []) {
      const bucket = buckets.get(periodStart(istanbulDay(new Date(item.createdAt)), granularity))
      if (!bucket) continue
      const first = !seen.has(item.reference)
      if (first) {
        seen.add(item.reference)
        unique.push(item)
        stats[item.status] += 1
        if (item.status === 'Succeeded') bucket.count += 1
      }
      if (item.status !== 'Succeeded') continue
      const amount = toKurus(item.amount)
      if (amount === null) return null
      const internal =
        item.type === 'Transfer' &&
        ownNumbers.has(item.sourceAccount?.accountNumber ?? '') &&
        ownNumbers.has(item.destinationAccount?.accountNumber ?? '')
      if (internal && first) totals.internal += amount
      if (internal && combined) continue
      const side = item.direction === 'Credit' ? 'in' : 'out'
      totals[side] += amount
      bucket[side] += amount
    }
  }

  return {
    in: fromKurus(totals.in),
    out: fromKurus(totals.out),
    internal: fromKurus(totals.internal),
    periods: [...buckets].map(([start, bucket]) => ({
      periodStart: start,
      in: fromKurus(bucket.in),
      out: fromKurus(bucket.out),
      count: bucket.count,
    })),
    stats,
    recent: unique.sort((a, b) => (a.createdAt < b.createdAt ? 1 : a.createdAt > b.createdAt ? -1 : 0)).slice(0, 5),
  }
}

export interface Bar extends Period {
  /** Sütun yüksekliği, en büyük tutara göre yüzde (0-100). */
  inHeight: number
  outHeight: number
}

/** Grafik ölçeği giriş ve çıkış için ortaktır; tutarlar kuruş olarak karşılaştırılır. */
export function toBars(periods: Period[]): Bar[] {
  const values = periods.map((period) => ({ in: toKurus(period.in) ?? 0n, out: toKurus(period.out) ?? 0n }))
  const max = values.reduce((top, value) => [value.in, value.out, top].reduce((a, b) => (b > a ? b : a)), 0n)
  const height = (value: bigint) => (max === 0n ? 0 : Number((value * 1000n) / max) / 10)
  return periods.map((period, index) => ({
    ...period,
    inHeight: height(values[index].in),
    outHeight: height(values[index].out),
  }))
}

/**
 * Giriş, çıkış ve varsa iç transferi 0 olan dönemleri çıkarır (K56); toplamlar etkilenmez.
 * Tutarlar kuruş olarak karşılaştırılır; okunamayan tutar gizlenmez.
 */
export function activePeriods<T extends { in: string; out: string; internalTransfers?: string }>(periods: T[]): T[] {
  return periods.filter((period) =>
    [period.in, period.out, period.internalTransfers ?? '0'].some((amount) => toKurus(amount) !== 0n),
  )
}
