import type { Session } from '../storage/session'
import { type ApiResult, invalidResponse, isRecord, request } from './client'

export const transactionTypes = ['Deposit', 'Withdrawal', 'Transfer'] as const
export type TransactionType = (typeof transactionTypes)[number]
export type TransactionStatus = 'Pending' | 'Succeeded' | 'Failed'
/** API'nin desteklediği sıralamalar; eksi azalan demektir. */
export const sorts = ['-createdAt', 'createdAt', '-amount', 'amount'] as const
export type Sort = (typeof sorts)[number]

export interface TransactionAccount {
  accountNumber: string
  maskedName?: string
}

export interface Transaction {
  reference: string
  type: TransactionType
  status: TransactionStatus
  amount: string
  currency: string
  createdAt: string
  description?: string
  sourceAccount?: TransactionAccount
  destinationAccount?: TransactionAccount
  completedAt?: string
}

/** Yön ve bakiye listelenen hesabındır; bakiye yalnızca başarılı işlemde gelir. */
export interface AccountTransaction extends Transaction {
  direction: 'Debit' | 'Credit'
  balanceAfter?: string
}

export interface TransactionPage {
  items: AccountTransaction[]
  /** Son sayfada yoktur. */
  nextCursor?: string
}

/** Değerler API'nin beklediği biçimdedir; boş olanlar gönderilmez. */
export interface HistoryQuery {
  from?: string
  to?: string
  type?: TransactionType
  minAmount?: string
  maxAmount?: string
  sort: Sort
}

const statuses: unknown[] = ['Pending', 'Succeeded', 'Failed']
const optionalString = (value: unknown): value is string | undefined =>
  value === undefined || typeof value === 'string'

function toAccount(value: unknown): TransactionAccount | undefined | null {
  if (value === undefined) return undefined
  if (!isRecord(value) || typeof value.accountNumber !== 'string' || !optionalString(value.maskedName)) return null
  return { accountNumber: value.accountNumber, maskedName: value.maskedName }
}

export function toTransaction(value: unknown): Transaction | null {
  if (!isRecord(value)) return null
  const { reference, type, status, amount, currency, createdAt, description, completedAt } = value
  const sourceAccount = toAccount(value.sourceAccount)
  const destinationAccount = toAccount(value.destinationAccount)
  if (
    typeof reference !== 'string' ||
    !transactionTypes.includes(type as TransactionType) ||
    !statuses.includes(status) ||
    typeof amount !== 'string' ||
    typeof currency !== 'string' ||
    typeof createdAt !== 'string' ||
    !optionalString(description) ||
    !optionalString(completedAt) ||
    sourceAccount === null ||
    destinationAccount === null
  ) {
    return null
  }
  return {
    reference,
    type: type as TransactionType,
    status: status as TransactionStatus,
    amount,
    currency,
    createdAt,
    description,
    sourceAccount,
    destinationAccount,
    completedAt,
  }
}

function toAccountTransaction(value: unknown): AccountTransaction | null {
  const transaction = toTransaction(value)
  if (!transaction || !isRecord(value)) return null
  const { direction, balanceAfter } = value
  if ((direction !== 'Debit' && direction !== 'Credit') || !optionalString(balanceAfter)) return null
  return { ...transaction, direction, balanceAfter }
}

export async function listTransactions(
  session: Session,
  accountId: string,
  query: HistoryQuery,
  { cursor, limit, signal }: { cursor?: string; limit: number; signal?: AbortSignal },
): Promise<ApiResult<TransactionPage>> {
  // URLSearchParams, saat farkındaki + işaretini %2B olarak yazar.
  const params = new URLSearchParams()
  for (const [name, value] of Object.entries(query)) {
    if (value) params.set(name, value)
  }
  params.set('limit', String(limit))
  if (cursor) params.set('cursor', cursor)
  const path = `/api/v1/accounts/${encodeURIComponent(accountId)}/transactions?${params}`
  const result = await request('GET', path, { session, signal })
  if (!result.ok) return result
  const { data } = result
  if (!isRecord(data) || !Array.isArray(data.items) || !optionalString(data.nextCursor)) return invalidResponse
  const items = data.items.map(toAccountTransaction)
  if (!items.every((item) => item !== null)) return invalidResponse
  return { ok: true, data: { items, nextCursor: data.nextCursor || undefined } }
}

/** 404: işlem yok ya da kullanıcı onu ne başlattı ne de başarılı transferin alıcısı. */
export async function getTransaction(
  session: Session,
  reference: string,
  signal?: AbortSignal,
): Promise<ApiResult<Transaction>> {
  const result = await request('GET', `/api/v1/transactions/${encodeURIComponent(reference)}`, { session, signal })
  if (!result.ok) return result
  const transaction = toTransaction(result.data)
  return transaction ? { ok: true, data: transaction } : invalidResponse
}
