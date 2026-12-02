// Raporlar ve ay sınırları Europe/Istanbul'a göredir (API böyle bekler).
const timeZone = 'Europe/Istanbul'

const dayParts = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' })

/** Anın İstanbul'daki günü: "2026-12-02". */
export function istanbulDay(now: Date): string {
  const parts = Object.fromEntries(dayParts.formatToParts(now).map(({ type, value }) => [type, value]))
  return `${parts.year}-${parts.month}-${parts.day}`
}

/** İçinde bulunulan ay; to, sonraki ayın ilk günüdür ve dahil değildir (endpoint 32). */
export function monthRange(now: Date): { from: string; to: string } {
  const [year, month] = istanbulDay(now).split('-').map(Number)
  const next = month === 12 ? `${year + 1}-01` : `${year}-${String(month + 1).padStart(2, '0')}`
  return { from: `${year}-${String(month).padStart(2, '0')}-01`, to: `${next}-01` }
}

/** "2026-12-02" → ertesi gün. */
export function nextDay(day: string): string {
  const date = new Date(`${day}T00:00:00Z`)
  date.setUTCDate(date.getUTCDate() + 1)
  return date.toISOString().slice(0, 10)
}

/** "2026-12-02" → önceki gün. */
export function previousDay(day: string): string {
  const date = new Date(`${day}T00:00:00Z`)
  date.setUTCDate(date.getUTCDate() - 1)
  return date.toISOString().slice(0, 10)
}

/**
 * Günün İstanbul'daki başlangıç anı (endpoint 30 saat farkıyla bir an ister).
 * shortcut: Türkiye 2016'dan beri yaz saati uygulamadan +03:00; kural değişirse Intl ile hesaplanmalı.
 */
export const dayStart = (day: string) => `${day}T00:00:00+03:00`

const dateTime = new Intl.DateTimeFormat('tr-TR', { timeZone, dateStyle: 'medium', timeStyle: 'short' })
const monthName = new Intl.DateTimeFormat('tr-TR', { timeZone, month: 'long', year: 'numeric' })

export const formatDateTime = (instant: string) => {
  const date = new Date(instant)
  return Number.isNaN(date.getTime()) ? instant : dateTime.format(date)
}

/** İstanbul gününden ("2026-12-01") ay adı; öğlen kullanılır ki saat farkı günü kaydırmasın. */
const dayName = new Intl.DateTimeFormat('tr-TR', { timeZone, dateStyle: 'medium' })

/** İstanbul günü ("2026-12-01"), örneğin "1 Ara 2026". */
export const formatDay = (day: string) => dayName.format(new Date(`${day}T12:00:00Z`))

export const formatMonth = (day: string) => monthName.format(new Date(`${day}T12:00:00Z`))

const shortMonth = new Intl.DateTimeFormat('tr-TR', { timeZone, month: 'short' })

/** Grafik ekseni için kısa ay adı, örneğin "Ara". */
export const formatMonthShort = (day: string) => shortMonth.format(new Date(`${day}T12:00:00Z`))
