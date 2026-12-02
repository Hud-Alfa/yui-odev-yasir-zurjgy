import type { Session } from '../storage/session'
import { type ApiResult, invalidResponse, isRecord, request } from './client'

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
