import { texts } from '../texts'
import { monthRange, nextDay, previousDay } from './dates'

/** Formdaki gün aralığı; bitiş günü dahildir. */
export interface DayRange {
  from: string
  to: string
}

export type RangeErrors = Partial<Record<keyof DayRange, string>>

const copy = texts.reports
const dayPattern = /^\d{4}-\d{2}-\d{2}$/

/** İstanbul'a göre bu ayın ilk ve son günü. */
export function thisMonth(now = new Date()): DayRange {
  const { from, to } = monthRange(now)
  return { from, to: previousDay(to) }
}

export function rangeErrors({ from, to }: DayRange): RangeErrors {
  const errors: RangeErrors = {}
  if (!dayPattern.test(from)) errors.from = from ? copy.check : copy.required
  if (!dayPattern.test(to)) errors.to = to ? copy.check : copy.required
  if (!errors.from && !errors.to && to < from) errors.to = copy.toBeforeFrom
  return errors
}

/** API'de to dahil değildir; formdaki bitiş gününün ertesi gönderilir. */
export const toApiRange = ({ from, to }: DayRange) => ({ from, to: nextDay(to) })
