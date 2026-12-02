import type { Session, User } from '../storage/session'
import { type ApiResult, invalidResponse, isRecord, request } from './client'

export async function login(email: string, password: string): Promise<ApiResult<string>> {
  const result = await request('POST', '/api/v1/auth/login', { body: { email, password } })
  if (!result.ok) return result
  const { data } = result
  return isRecord(data) && typeof data.accessToken === 'string' && data.accessToken
    ? { ok: true, data: data.accessToken }
    : invalidResponse
}

export interface Registration {
  email: string
  password: string
  firstName: string
  lastName: string
  phone: string
}

/** Boş telefon gönderilmez; API boş string'i geçersiz sayar. */
export const register = ({ phone, ...rest }: Registration) =>
  request('POST', '/api/v1/customers', { body: phone ? { ...rest, phone } : rest })

export const verifyEmail = (email: string, code: string) =>
  request('POST', '/api/v1/auth/email-verification', { body: { email, code } })

/** Cevap e-postanın kayıtlı olup olmadığından bağımsız olarak 202'dir. */
export const resendEmailCode = (email: string) =>
  request('POST', '/api/v1/auth/email-verification/resend', { body: { email } })

/** Oturum yerelde zaten bitmiştir; istek eski token'la ve süre sınırıyla gider. */
export const logout = (token: string) =>
  request('POST', '/api/v1/auth/logout', { token, signal: AbortSignal.timeout(10_000) })

export async function getMe(session: Session): Promise<ApiResult<User>> {
  const result = await request('GET', '/api/v1/me', { session })
  if (!result.ok) return result
  const { data } = result
  if (
    !isRecord(data) ||
    typeof data.email !== 'string' ||
    (data.role !== 'Customer' && data.role !== 'Admin')
  ) {
    return invalidResponse
  }
  const user: User = { email: data.email, role: data.role }
  if (data.role === 'Customer') {
    if (typeof data.customerId !== 'string' || typeof data.customerStatus !== 'string') return invalidResponse
    user.customerId = data.customerId
    user.customerStatus = data.customerStatus
  }
  return { ok: true, data: user }
}
