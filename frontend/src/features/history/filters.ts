import { type HistoryQuery, type Sort, sorts, type TransactionType, transactionTypes } from '../../api/transactions'
import { texts } from '../../texts'
import type { FieldErrors } from '../auth/authValues'
import { dayStart, nextDay } from '../dates'
import { toKurus } from '../money'

/** Formdaki ham değerler; adları API parametreleriyle aynıdır, sunucu hataları alanlara doğrudan bağlanır. */
export interface FilterValues {
  from: string
  to: string
  type: '' | TransactionType
  minAmount: string
  maxAmount: string
  sort: Sort
}

export const emptyFilters: FilterValues = { from: '', to: '', type: '', minAmount: '', maxAmount: '', sort: '-createdAt' }

const messages = texts.history.filters
// AmountText.Pattern ile aynı.
const amountPattern = /^(0|[1-9][0-9]{0,16})(\.[0-9]{1,2})?$/
const dayPattern = /^\d{4}-\d{2}-\d{2}$/

const normalizeAmount = (text: string) => text.trim().replace(',', '.')

/** Sunucunun reddedeceği değerleri önceden yakalar; son sözü yine API söyler. */
export function toQuery(values: FilterValues): { query: HistoryQuery } | { errors: FieldErrors<FilterValues> } {
  const errors: FieldErrors<FilterValues> = {}
  const minAmount = normalizeAmount(values.minAmount)
  const maxAmount = normalizeAmount(values.maxAmount)
  if (minAmount && !amountPattern.test(minAmount)) errors.minAmount = messages.amount
  if (maxAmount && !amountPattern.test(maxAmount)) errors.maxAmount = messages.amount
  if (!errors.minAmount && !errors.maxAmount && minAmount && maxAmount && toKurus(maxAmount)! < toKurus(minAmount)!) {
    errors.maxAmount = messages.maxBelowMin
  }
  if (values.from && !dayPattern.test(values.from)) errors.from = messages.check
  if (values.to && !dayPattern.test(values.to)) errors.to = messages.check
  if (!errors.from && !errors.to && values.from && values.to && values.to < values.from) errors.to = messages.toBeforeFrom
  if (!transactionTypes.includes(values.type as TransactionType) && values.type) errors.type = messages.check
  if (!sorts.includes(values.sort)) errors.sort = messages.check
  if (Object.keys(errors).length > 0) return { errors }

  return {
    query: {
      // Bitiş günü dahil olsun diye to, ertesi günün başlangıcıdır (API'de to dahil değildir).
      from: values.from ? dayStart(values.from) : undefined,
      to: values.to ? dayStart(nextDay(values.to)) : undefined,
      type: values.type || undefined,
      minAmount: minAmount || undefined,
      maxAmount: maxAmount || undefined,
      sort: values.sort,
    },
  }
}

export const filterFields = Object.keys(emptyFilters) as (keyof FilterValues)[]
