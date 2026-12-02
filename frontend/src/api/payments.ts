import type { Session } from '../storage/session'
import { type ApiResult, invalidResponse, isRecord, request } from './client'
import { type Transaction, toTransaction } from './transactions'

export type PaymentKind = 'transfer' | 'deposit' | 'withdrawal'

/** Hazırlanmış transfer veya çekme; para onaylanana kadar hareket etmez. */
export interface Authorization {
  id: string
  sourceAccount: string
  destinationAccount?: string
  recipientMaskedName?: string
  amount: string
  description?: string
  detailsHash: string
  expiresAt: string
}

export interface PaymentInput {
  accountId: string
  /** API biçiminde, örneğin "1250.50". */
  amount: string
  description?: string
  /** Yalnızca transferde. */
  destinationAccountNumber?: string
}

const optional = (value: unknown): value is string | undefined => value === undefined || typeof value === 'string'

function toAuthorization(value: unknown): Authorization | null {
  if (!isRecord(value)) return null
  const { id, sourceAccount, destinationAccount, recipientMaskedName, amount, description, detailsHash, expiresAt } =
    value
  return typeof id === 'string' &&
    typeof sourceAccount === 'string' &&
    typeof amount === 'string' &&
    typeof detailsHash === 'string' &&
    /^[0-9a-f]{64}$/.test(detailsHash) &&
    typeof expiresAt === 'string' &&
    optional(destinationAccount) &&
    optional(recipientMaskedName) &&
    optional(description)
    ? { id, sourceAccount, destinationAccount, recipientMaskedName, amount, description, detailsHash, expiresAt }
    : null
}

const toResult = (result: ApiResult<unknown>): ApiResult<Transaction> => {
  if (!result.ok) return result
  const transaction = toTransaction(result.data)
  return transaction ? { ok: true, data: transaction } : invalidResponse
}

/** Para taşımaz; tekrar hazırlamak güvenlidir. */
export async function prepare(
  session: Session,
  kind: 'transfer' | 'withdrawal',
  { accountId, amount, description, destinationAccountNumber }: PaymentInput,
): Promise<ApiResult<Authorization>> {
  const body = {
    sourceAccountId: accountId,
    ...(kind === 'transfer' ? { destinationAccountNumber } : {}),
    amount,
    currency: 'TRY',
    description,
  }
  const result = await request('POST', `/api/v1/${kind === 'transfer' ? 'transfers' : 'withdrawals'}/authorizations`, {
    session,
    body,
  })
  if (!result.ok) return result
  const authorization = toAuthorization(result.data)
  return authorization ? { ok: true, data: authorization } : invalidResponse
}

/** Yetkilendirme kimliği anahtardır; aynı kimlikle tekrar ilk sonucu döndürür. */
export const confirm = async (session: Session, authorizationId: string, detailsHash: string, pin: string) =>
  toResult(
    await request('POST', `/api/v1/payment-authorizations/${encodeURIComponent(authorizationId)}/confirm`, {
      session,
      body: { pin, detailsHash },
    }),
  )

export interface DepositBody {
  amount: string
  currency: 'TRY'
  description?: string
}

export const deposit = async (session: Session, accountId: string, key: string, body: DepositBody) =>
  toResult(
    await request('POST', `/api/v1/accounts/${encodeURIComponent(accountId)}/deposits`, {
      session,
      body,
      idempotencyKey: key,
    }),
  )

export const requestPinCode = (session: Session, password: string) =>
  request('POST', '/api/v1/me/pin/codes', { session, body: { password } })

export const setPin = (session: Session, password: string, code: string, pin: string) =>
  request('POST', '/api/v1/me/pin', { session, body: { password, code, pin } })

/** Endpoint 39. Otomatik tekrar yok; 503'te limitin değişip değişmediği bilinmez. */
export const setTransactionLimit = (session: Session, amount: string, pin: string) =>
  request('PUT', '/api/v1/me/transaction-limit', { session, body: { amount, pin } })
