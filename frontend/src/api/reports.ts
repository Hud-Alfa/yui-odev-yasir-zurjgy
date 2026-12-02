import type { Session } from '../storage/session'
import { type ApiResult, invalidResponse, isRecord, request } from './client'
import { type AccountTransaction, type TransactionType, transactionTypes } from './transactions'

export interface MovementTotals {
  openingBalance: string
  in: string
  out: string
  closingBalance: string
}

/**
 * from ve to Europe/Istanbul günleridir (YYYY-MM-DD), to dahil değildir.
 * Toplamlar her sayfada bütün aralığı kapsar; hareketler kullanılmadığı için tek satır istenir.
 */
export async function getMovementTotals(
  session: Session,
  accountId: string,
  range: { from: string; to: string },
  signal?: AbortSignal,
): Promise<ApiResult<MovementTotals>> {
  const params = new URLSearchParams({ ...range, limit: '1' })
  const path = `/api/v1/reports/accounts/${encodeURIComponent(accountId)}/movements?${params}`
  const result = await request('GET', path, { session, signal })
  if (!result.ok) return result
  const { data } = result
  if (!isRecord(data)) return invalidResponse
  const totals = { openingBalance: data.openingBalance, in: data.in, out: data.out, closingBalance: data.closingBalance }
  return Object.values(totals).every((value) => typeof value === 'string')
    ? { ok: true, data: totals as MovementTotals }
    : invalidResponse
}

export const granularities = ['Daily', 'Weekly', 'Monthly'] as const
export type Granularity = (typeof granularities)[number]

export interface ReportRange {
  from: string
  to: string
}

export interface MoneyTotals {
  in: string
  out: string
  internalTransfers: string
}

export interface PeriodTotals extends MoneyTotals {
  periodStart: string
  count: number
}

export interface TransactionStats {
  pending: number
  succeeded: number
  failed: number
  /** 0-1 arası; sonuçlanan işlem yoksa API göndermez. */
  successRate?: number
}

export interface AdminReport {
  totals: MoneyTotals
  periods: PeriodTotals[]
  stats: TransactionStats
}

const toTotals = (value: unknown): MoneyTotals | null =>
  isRecord(value) && [value.in, value.out, value.internalTransfers].every((item) => typeof item === 'string')
    ? { in: value.in as string, out: value.out as string, internalTransfers: value.internalTransfers as string }
    : null

const toPeriod = (value: unknown): PeriodTotals | null => {
  const totals = toTotals(value)
  return totals && isRecord(value) && typeof value.periodStart === 'string' && typeof value.count === 'number'
    ? { ...totals, periodStart: value.periodStart, count: value.count }
    : null
}

const toStats = (value: unknown): TransactionStats | null => {
  if (!isRecord(value)) return null
  const { pending, succeeded, failed, successRate } = value
  if (![pending, succeeded, failed].every((item) => typeof item === 'number')) return null
  if (successRate !== undefined && typeof successRate !== 'number') return null
  return { pending: pending as number, succeeded: succeeded as number, failed: failed as number, successRate }
}

/** Endpoint 34-36 (yalnızca admin). Üçü aynı aralıkla birlikte istenir; biri başarısızsa rapor gösterilmez. */
export async function getAdminReport(
  session: Session,
  range: ReportRange,
  granularity: Granularity,
  signal?: AbortSignal,
): Promise<ApiResult<AdminReport>> {
  const query = (extra: Record<string, string> = {}) => new URLSearchParams({ ...range, ...extra })
  const [summary, periods, stats] = await Promise.all([
    request('GET', `/api/v1/reports/summary?${query()}`, { session, signal }),
    request('GET', `/api/v1/reports/periods?${query({ granularity })}`, { session, signal }),
    request('GET', `/api/v1/reports/transaction-stats?${query()}`, { session, signal }),
  ])
  if (!summary.ok) return summary
  if (!periods.ok) return periods
  if (!stats.ok) return stats
  const totals = toTotals(summary.data)
  const rows = Array.isArray(periods.data) ? periods.data.map(toPeriod) : null
  const counts = toStats(stats.data)
  if (!totals || !rows || rows.some((row) => row === null) || !counts) return invalidResponse
  return { ok: true, data: { totals, periods: rows as PeriodTotals[], stats: counts } }
}

const isType = (value: unknown): value is TransactionType => transactionTypes.includes(value as TransactionType)

/** Hareket, hesaba geçmiş (başarılı) işlemdir; liste bileşeni aynı kalsın diye işlem satırına çevrilir. */
const toMovement = (value: unknown): AccountTransaction | null => {
  if (!isRecord(value)) return null
  const { reference, type, direction, amount, currency, balanceAfter, postedAt, description } = value
  return [reference, amount, currency, balanceAfter, postedAt].every((item) => typeof item === 'string') &&
    isType(type) &&
    (direction === 'Credit' || direction === 'Debit') &&
    (description === undefined || typeof description === 'string')
    ? {
        reference: reference as string,
        type,
        status: 'Succeeded',
        direction,
        amount: amount as string,
        currency: currency as string,
        balanceAfter: balanceAfter as string,
        createdAt: postedAt as string,
        description,
      }
    : null
}

export interface MovementPage extends MovementTotals {
  items: AccountTransaction[]
  nextCursor?: string
}

/** Endpoint 32 hareketleriyle; cursor, aynı from/to ile verilir. */
export async function listMovements(
  session: Session,
  accountId: string,
  range: ReportRange,
  { cursor, limit, signal }: { cursor?: string; limit: number; signal?: AbortSignal },
): Promise<ApiResult<MovementPage>> {
  const params = new URLSearchParams({ ...range, limit: String(limit) })
  if (cursor) params.set('cursor', cursor)
  const path = `/api/v1/reports/accounts/${encodeURIComponent(accountId)}/movements?${params}`
  const result = await request('GET', path, { session, signal })
  if (!result.ok) return result
  const { data } = result
  if (!isRecord(data) || !Array.isArray(data.items)) return invalidResponse
  const totals = [data.openingBalance, data.in, data.out, data.closingBalance]
  const items = data.items.map(toMovement)
  if (!totals.every((value) => typeof value === 'string') || items.some((item) => item === null)) return invalidResponse
  if (data.nextCursor !== undefined && typeof data.nextCursor !== 'string') return invalidResponse
  return {
    ok: true,
    data: {
      openingBalance: data.openingBalance as string,
      in: data.in as string,
      out: data.out as string,
      closingBalance: data.closingBalance as string,
      items: items as AccountTransaction[],
      nextCursor: data.nextCursor,
    },
  }
}
