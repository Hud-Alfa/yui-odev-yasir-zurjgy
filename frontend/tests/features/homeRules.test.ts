import { expect, it } from 'vitest'
import { monthRange } from '../../src/features/dates'
import { toQuery } from '../../src/features/history/filters'

it('takes the month from the Istanbul calendar', () => {
  // UTC'de hâlâ 30 Kasım, İstanbul'da 1 Aralık 00:30.
  expect(monthRange(new Date('2026-11-30T21:30:00Z'))).toEqual({ from: '2026-12-01', to: '2027-01-01' })
  expect(monthRange(new Date('2026-11-30T20:30:00Z'))).toEqual({ from: '2026-11-01', to: '2026-12-01' })
})

it('turns the filters into API values and rejects what the API would reject', () => {
  expect(
    toQuery({ from: '2026-12-01', to: '2026-12-02', type: 'Deposit', minAmount: '10,5', maxAmount: '', sort: 'amount' }),
  ).toEqual({
    query: {
      from: '2026-12-01T00:00:00+03:00',
      // Bitiş günü dahil: API'ye ertesi günün başı gider.
      to: '2026-12-03T00:00:00+03:00',
      type: 'Deposit',
      minAmount: '10.5',
      maxAmount: undefined,
      sort: 'amount',
    },
  })
  expect(
    toQuery({ from: '2026-12-02', to: '2026-12-01', type: '', minAmount: '1.234', maxAmount: '5', sort: '-createdAt' }),
  ).toEqual({
    errors: {
      to: 'Bitiş tarihi başlangıçtan önce olamaz',
      minAmount: 'Tutarı 1250,50 gibi, en çok 2 kuruş hanesiyle yazın',
    },
  })
  expect(toQuery({ from: '', to: '', type: '', minAmount: '20', maxAmount: '10', sort: '-createdAt' })).toEqual({
    errors: { maxAmount: 'En çok tutar en az tutardan küçük olamaz' },
  })
})
