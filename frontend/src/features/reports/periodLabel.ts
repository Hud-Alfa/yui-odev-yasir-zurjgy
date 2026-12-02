import type { Granularity } from '../../api/reports'
import { texts } from '../../texts'
import { formatDay, formatMonth } from '../dates'

/** Dönem başlangıcından tablo ve grafik etiketi. */
export const periodLabel: Record<Granularity, (day: string) => string> = {
  Daily: formatDay,
  Weekly: (day) => texts.reports.week(formatDay(day)),
  Monthly: formatMonth,
}
