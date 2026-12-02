import type { Session } from '../storage/session'
import { type ApiResult, invalidResponse, isRecord, request } from './client'

/** /me ad döndürmez; ad müşterinin kendi profilinden (endpoint 10) okunur, profilin geri kalanı tutulmaz. */
export async function getFirstName(
  session: Session,
  customerId: string,
  signal?: AbortSignal,
): Promise<ApiResult<string>> {
  const result = await request('GET', `/api/v1/customers/${encodeURIComponent(customerId)}`, { session, signal })
  if (!result.ok) return result
  return isRecord(result.data) && typeof result.data.firstName === 'string'
    ? { ok: true, data: result.data.firstName }
    : invalidResponse
}
