import type { ApiError } from '../../api/client'
import type { DepositBody } from '../../api/payments'
import { fromKurus, toKurus } from '../money'

/** PinRules ile aynı: 6 rakam; tek rakam tekrarı ve ±1 adımlı dizi olamaz. Son sözü API söyler. */
export function isPinAllowed(pin: string): boolean {
  if (!/^\d{6}$/.test(pin)) return false
  const step = pin.charCodeAt(1) - pin.charCodeAt(0)
  if (step < -1 || step > 1) return true
  return [...pin].some((digit, index) => index > 0 && digit.charCodeAt(0) - pin.charCodeAt(index - 1) !== step)
}

export const isPinShape = (pin: string) => /^\d{6}$/.test(pin)

// AmountText.Pattern ile aynı.
const amountPattern = /^(0|[1-9][0-9]{0,16})(\.[0-9]{1,2})?$/

/** "1.250,5" değil, "1250,5" veya "1250.50" kabul edilir; sonuç "1250.50". Sıfır ve biçim hatası null. */
export function parseAmount(text: string): string | null {
  const value = text.trim().replace(',', '.')
  if (!amountPattern.test(value)) return null
  const kurus = toKurus(value)
  return kurus && kurus > 0n ? fromKurus(kurus) : null
}

/**
 * Sonucu bilinmeyen onayın kaydı. JWT ve PIN asla yazılmaz.
 * Transfer/çekme: yetkilendirme kimliği; yükleme: anahtar ve aynı gövde.
 */
export type PendingRecord =
  | { userId: string; authorizationId: string; detailsHash: string }
  | { userId: string; accountId: string; key: string; body: DepositBody }

const pendingKey = 'paysync.pending'

const isText = (value: unknown): value is string => typeof value === 'string' && value.length > 0

function parsePending(text: string | null): PendingRecord | null {
  if (!text) return null
  let data: unknown
  try {
    data = JSON.parse(text)
  } catch {
    return null
  }
  if (typeof data !== 'object' || data === null) return null
  const record = data as Record<string, unknown>
  if (!isText(record.userId)) return null
  if (isText(record.authorizationId) && isText(record.detailsHash)) {
    return { userId: record.userId, authorizationId: record.authorizationId, detailsHash: record.detailsHash }
  }
  const body = record.body as Record<string, unknown> | null
  if (
    isText(record.accountId) &&
    isText(record.key) &&
    typeof body === 'object' &&
    body !== null &&
    isText(body.amount) &&
    body.currency === 'TRY' &&
    (body.description === undefined || typeof body.description === 'string')
  ) {
    const { amount, description } = body as { amount: string; description?: string }
    return { userId: record.userId, accountId: record.accountId, key: record.key, body: { amount, currency: 'TRY', description } }
  }
  return null
}

/** Başka kullanıcının veya bozuk kaydı silinir ve yok sayılır. */
export function readPending(userId: string): PendingRecord | null {
  try {
    const record = parsePending(sessionStorage.getItem(pendingKey))
    if (record?.userId === userId) return record
    sessionStorage.removeItem(pendingKey)
  } catch {
    // Depolama kapalıysa kurtarma yoktur; işlem yine sunucuda tekildir.
  }
  return null
}

/** Yazılamazsa false; çağıran yine de isteği gönderebilir, yalnızca sayfa kapanırsa kurtarma olmaz. */
export function writePending(record: PendingRecord): boolean {
  try {
    sessionStorage.setItem(pendingKey, JSON.stringify(record))
    return true
  } catch {
    return false
  }
}

export function clearPending() {
  try {
    sessionStorage.removeItem(pendingKey)
  } catch {
    // Depolama kapalıysa silinecek kayıt da yoktur.
  }
}

/** Kullanıcı değiştiyse önceki kullanıcının kaydı silinir. */
export const keepPendingOnlyFor = (userId: string) => void readPending(userId)

/**
 * İşlemin olmadığı ya da sonucunun bilindiği hatalar.
 * 401, 409, 429, 5xx ve ağ hatası belirsizdir; 500'de yalnızca INTEGRITY_CHECK_FAILED kesindir.
 */
export function isDefinite(error: ApiError): boolean {
  if (error.kind !== 'http') return false
  if (error.status === 500) return error.code === 'INTEGRITY_CHECK_FAILED'
  return error.status < 500 && ![401, 409, 429].includes(error.status)
}

/** PIN_INCORRECT kesindir ama kayıt kalır: aynı kimlikle doğru PIN'le yeniden onaylanabilir. */
export const keepsPending = (error: ApiError) => error.kind === 'http' && error.code === 'PIN_INCORRECT'
