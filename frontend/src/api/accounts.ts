import type { Session } from '../storage/session'
import { type ApiResult, invalidResponse, isRecord, request } from './client'

export interface Account {
  id: string
  accountNumber: string
  currency: string
  /** API'deki gibi string, örneğin "1250.50". */
  balance: string
  status: 'Active' | 'Passive' | 'Closed'
}

const statuses: unknown[] = ['Active', 'Passive', 'Closed']

function toAccount(item: unknown): Account | null {
  if (!isRecord(item)) return null
  const { id, accountNumber, currency, balance, status } = item
  return typeof id === 'string' &&
    typeof accountNumber === 'string' &&
    typeof currency === 'string' &&
    typeof balance === 'string' &&
    statuses.includes(status)
    ? { id, accountNumber, currency, balance, status: status as Account['status'] }
    : null
}

const accountsPath = (customerId: string) => `/api/v1/customers/${encodeURIComponent(customerId)}/accounts`

/** Sıra API'nin sırasıdır (createdAt, id). */
export async function listAccounts(
  session: Session,
  customerId: string,
  signal?: AbortSignal,
): Promise<ApiResult<Account[]>> {
  const result = await request('GET', accountsPath(customerId), { session, signal })
  if (!result.ok) return result
  if (!Array.isArray(result.data)) return invalidResponse
  const accounts = result.data.map(toAccount)
  return accounts.every((account) => account !== null) ? { ok: true, data: accounts } : invalidResponse
}

/** 404: hesap yok ya da kullanıcıya kapalı; hangisi olduğu söylenmez. */
export async function getAccount(session: Session, id: string, signal?: AbortSignal): Promise<ApiResult<Account>> {
  const result = await request('GET', `/api/v1/accounts/${encodeURIComponent(id)}`, { session, signal })
  if (!result.ok) return result
  const account = toAccount(result.data)
  return account ? { ok: true, data: account } : invalidResponse
}

/** Idempotency-Key yok; çağıran otomatik tekrar etmemeli. */
export const openAccount = (session: Session, customerId: string) =>
  request('POST', accountsPath(customerId), { session, body: { currency: 'TRY' } })

/** Endpoint 19 (yalnızca admin); gerekçe zorunlu. Cevaptaki hesap satırın yeni hâlidir. */
export async function changeAccountStatus(
  session: Session,
  id: string,
  status: 'Active' | 'Passive',
  reason: string,
): Promise<ApiResult<Account>> {
  const path = `/api/v1/accounts/${encodeURIComponent(id)}/status`
  const result = await request('PATCH', path, { session, body: { status, reason } })
  if (!result.ok) return result
  const account = toAccount(result.data)
  return account ? { ok: true, data: account } : invalidResponse
}
