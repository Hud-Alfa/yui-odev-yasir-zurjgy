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

export const customerStatuses = ['PendingApproval', 'Active', 'Rejected', 'Suspended'] as const
export type CustomerStatus = (typeof customerStatuses)[number]

export interface CustomerRow {
  id: string
  email: string
  firstName: string
  lastName: string
  createdAt: string
  status: CustomerStatus
}

const isCustomerRow = (value: unknown): value is CustomerRow =>
  isRecord(value) &&
  ['id', 'email', 'firstName', 'lastName', 'createdAt'].every((key) => typeof value[key] === 'string') &&
  customerStatuses.includes(value.status as CustomerStatus)

export const customerPageSize = 100

/** Endpoint 9. Bekleyenler en eskiden işlenir, diğer durumlarda en yeni kayıt önce gelir. */
export async function listCustomers(
  session: Session,
  status: CustomerStatus,
  page: number,
  signal?: AbortSignal,
): Promise<ApiResult<{ items: CustomerRow[]; hasNext: boolean }>> {
  const query = new URLSearchParams({
    status,
    sort: status === 'PendingApproval' ? 'createdAt' : '-createdAt',
    page: String(page),
    pageSize: String(customerPageSize),
  })
  const result = await request('GET', `/api/v1/customers?${query}`, { session, signal })
  if (!result.ok) return result
  const data = result.data
  if (!isRecord(data) || !Array.isArray(data.items) || typeof data.hasNext !== 'boolean') return invalidResponse
  // Kişisel veriden yalnızca ekranda gösterilen alanlar tutulur.
  const items = data.items.filter(isCustomerRow).map(({ id, email, firstName, lastName, createdAt, status }) => ({
    id,
    email,
    firstName,
    lastName,
    createdAt,
    status,
  }))
  return items.length === data.items.length ? { ok: true, data: { items, hasNext: data.hasNext } } : invalidResponse
}

export type CustomerAction = 'approve' | 'reject' | 'suspend' | 'reactivate'

/** Endpoint 12-15; onay dışındakiler gerekçe ister. Cevaptaki profil kullanılmaz, satır listeden düşer. */
export async function changeCustomerStatus(
  session: Session,
  id: string,
  action: CustomerAction,
  reason?: string,
): Promise<ApiResult<undefined>> {
  const path = `/api/v1/customers/${encodeURIComponent(id)}/${action}`
  const result = await request('POST', path, { session, body: action === 'approve' ? undefined : { reason } })
  return result.ok ? { ok: true, data: undefined } : result
}

export interface ProfileValues {
  firstName: string
  lastName: string
  /** Boşsa null gider; telefon kaldırılır. */
  phone: string | null
}

export interface Profile extends ProfileValues {
  version: number
}

// Profilden yalnızca düzenlenen alanlar tutulur.
function toProfile(data: unknown): Profile | null {
  if (!isRecord(data)) return null
  const { firstName, lastName, phone, version } = data
  return typeof firstName === 'string' &&
    typeof lastName === 'string' &&
    (phone === null || phone === undefined || typeof phone === 'string') &&
    typeof version === 'number'
    ? { firstName, lastName, phone: phone ?? null, version }
    : null
}

/** Endpoint 10; müşteri yalnızca kendi profilini okur. */
export async function getProfile(session: Session, customerId: string, signal?: AbortSignal): Promise<ApiResult<Profile>> {
  const result = await request('GET', `/api/v1/customers/${encodeURIComponent(customerId)}`, { session, signal })
  if (!result.ok) return result
  const profile = toProfile(result.data)
  return profile ? { ok: true, data: profile } : invalidResponse
}

/** Endpoint 11; version eşleşmezse 409 CONCURRENCY_CONFLICT. */
export async function updateProfile(
  session: Session,
  customerId: string,
  values: ProfileValues,
  version: number,
): Promise<ApiResult<Profile>> {
  const path = `/api/v1/customers/${encodeURIComponent(customerId)}`
  const result = await request('PUT', path, { session, body: { ...values, version } })
  if (!result.ok) return result
  const profile = toProfile(result.data)
  return profile ? { ok: true, data: profile } : invalidResponse
}
