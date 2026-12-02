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

export interface PendingCustomer {
  id: string
  email: string
  firstName: string
  lastName: string
  createdAt: string
}

const isPendingCustomer = (value: unknown): value is PendingCustomer =>
  isRecord(value) &&
  ['id', 'email', 'firstName', 'lastName', 'createdAt'].every((key) => typeof value[key] === 'string')

/** Endpoint 9: en eski kayıt önce; bir sayfadan fazlası varsa hasNext döner. */
export async function listPendingCustomers(
  session: Session,
  signal?: AbortSignal,
): Promise<ApiResult<{ items: PendingCustomer[]; hasNext: boolean }>> {
  const query = new URLSearchParams({ status: 'PendingApproval', sort: 'createdAt', page: '1', pageSize: '100' })
  const result = await request('GET', `/api/v1/customers?${query}`, { session, signal })
  if (!result.ok) return result
  const data = result.data
  if (!isRecord(data) || !Array.isArray(data.items) || typeof data.hasNext !== 'boolean') return invalidResponse
  // Kişisel veriden yalnızca ekranda gösterilen alanlar tutulur.
  const items = data.items.filter(isPendingCustomer).map(({ id, email, firstName, lastName, createdAt }) => ({
    id,
    email,
    firstName,
    lastName,
    createdAt,
  }))
  return items.length === data.items.length ? { ok: true, data: { items, hasNext: data.hasNext } } : invalidResponse
}

/** Endpoint 12-13; cevaptaki profil kullanılmaz, satır listeden düşer. */
export async function decideCustomer(
  session: Session,
  id: string,
  decision: { approve: true } | { approve: false; reason: string },
): Promise<ApiResult<undefined>> {
  const path = `/api/v1/customers/${encodeURIComponent(id)}/${decision.approve ? 'approve' : 'reject'}`
  const result = await request('POST', path, { session, body: decision.approve ? undefined : { reason: decision.reason } })
  return result.ok ? { ok: true, data: undefined } : result
}
