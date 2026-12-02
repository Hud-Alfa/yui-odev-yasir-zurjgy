import { expect, it } from 'vitest'
import type { AccountTransaction } from '../../src/api/transactions'
import { directionOf } from '../../src/features/history/status'
import {
  activePeriods,
  buildReport,
  lastMonths,
  loadTransactions,
  periodStart,
  periodStarts,
  toBars,
} from '../../src/features/reports/clientReport'
import { createSession } from '../../src/storage/session'
import { transaction } from '../app/signedIn'
import { fakeApi, type Handler, problem, reply } from '../fakeApi'

const A = '100000000001'
const B = '100000000002'
const own = new Set([A, B])
const range = { from: '2026-11-01', to: '2026-12-31' }

const tx = (reference: string, extra: Partial<AccountTransaction>): AccountTransaction => ({
  reference,
  type: 'Deposit',
  status: 'Succeeded',
  direction: 'Credit',
  amount: '100.00',
  currency: 'TRY',
  createdAt: '2026-12-01T10:00:00Z',
  ...extra,
})

// A'dan B'ye 30 TL: iki hesabın listesinde de görünür.
const internalOut = tx('TX-I', {
  type: 'Transfer',
  direction: 'Debit',
  amount: '30.00',
  sourceAccount: { accountNumber: A },
  destinationAccount: { accountNumber: B },
})
const byAccount = {
  a: [
    tx('TX-D', { destinationAccount: { accountNumber: A } }),
    internalOut,
    tx('TX-W', { type: 'Withdrawal', direction: 'Debit', amount: '20.50', createdAt: '2026-11-15T10:00:00Z' }),
    tx('TX-P', { status: 'Pending', amount: '999.00' }),
  ],
  b: [{ ...internalOut, direction: 'Credit' as const }, tx('TX-F', { status: 'Failed', type: 'Transfer', direction: 'Debit' })],
}

it('counts transfers between own accounts once and outside in and out for all accounts', () => {
  const report = buildReport(byAccount, ['a', 'b'], own, range, 'Monthly')!
  expect(report).toMatchObject({ in: '100.00', out: '20.50', internal: '30.00' })
  expect(report.stats).toEqual({ Succeeded: 3, Pending: 1, Failed: 1 })
  expect(report.periods).toEqual([
    { periodStart: '2026-11-01', in: '0.00', out: '20.50', count: 1 },
    { periodStart: '2026-12-01', in: '100.00', out: '0.00', count: 2 },
  ])
  expect(report.recent.map((item) => item.reference)).toEqual(['TX-D', 'TX-I', 'TX-P', 'TX-F', 'TX-W'])
})

it('counts the real in and out of one filtered account', () => {
  expect(buildReport(byAccount, ['a'], own, range, 'Monthly')).toMatchObject({ in: '100.00', out: '50.50', internal: '30.00' })
  expect(buildReport(byAccount, ['b'], own, range, 'Monthly')).toMatchObject({ in: '30.00', out: '0.00' })
})

it('skips transactions outside the range and rejects a broken amount', () => {
  const late = { a: [tx('TX-L', { createdAt: '2027-01-01T00:30:00+03:00' })] }
  expect(buildReport(late, ['a'], own, range, 'Daily')!.stats.Succeeded).toBe(0)
  expect(buildReport({ a: [tx('TX-X', { amount: '1e3' })] }, ['a'], own, range, 'Daily')).toBeNull()
})

it('starts weeks on Monday and months on the first, by the Istanbul day', () => {
  expect(periodStart('2026-12-06', 'Weekly')).toBe('2026-11-30')
  expect(periodStart('2026-11-30', 'Weekly')).toBe('2026-11-30')
  expect(periodStart('2026-12-17', 'Monthly')).toBe('2026-12-01')
  expect(periodStarts({ from: '2026-12-01', to: '2026-12-14' }, 'Weekly')).toEqual(['2026-11-30', '2026-12-07', '2026-12-14'])
  expect(periodStarts({ from: '2026-12-30', to: '2027-01-01' }, 'Daily')).toEqual(['2026-12-30', '2026-12-31', '2027-01-01'])
})

it('takes the last six months across a year boundary', () => {
  // UTC'de hâlâ 2026, İstanbul'da 1 Ocak 2027.
  expect(lastMonths(new Date('2026-12-31T22:00:00Z'), 6)).toEqual({ from: '2026-08-01', to: '2027-01-01' })
  expect(lastMonths(new Date('2026-12-02T10:00:00Z'), 6)).toEqual({ from: '2026-07-01', to: '2026-12-02' })
})

it('scales the chart bars to the largest amount, exactly for big values', () => {
  const bars = toBars([
    { periodStart: '2026-11-01', in: '99999999999999999.99', out: '0.00', count: 1 },
    { periodStart: '2026-12-01', in: '25000000000000000.00', out: '50000000000000000.00', count: 2 },
  ])
  expect(bars.map((bar) => [bar.inHeight, bar.outHeight])).toEqual([
    [100, 0],
    [25, 50],
  ])
  expect(toBars([{ periodStart: '2026-12-01', in: '0.00', out: '0.00', count: 0 }])[0].inHeight).toBe(0)
})

it('tells the direction from the own account numbers', () => {
  expect(directionOf({ sourceAccount: { accountNumber: A }, destinationAccount: { accountNumber: B } }, own)).toBe('internal')
  expect(directionOf({ sourceAccount: { accountNumber: A }, destinationAccount: { accountNumber: '********9999' } }, own)).toBe('out')
  expect(directionOf({ sourceAccount: { accountNumber: '********9999' }, destinationAccount: { accountNumber: B } }, own)).toBe('in')
  expect(directionOf({}, own)).toBeUndefined()
})

const path = (id: string) => `GET /api/v1/accounts/${id}/transactions`
const ids = ['1', '2', '3', '4', '5']

it('loads at most three accounts at a time', async () => {
  let open = 0
  let peak = 0
  const slow: Handler = async (init) => {
    peak = Math.max(peak, ++open)
    await new Promise((done) => setTimeout(done, 5))
    open--
    return reply(200, { items: [] })(init)
  }
  fakeApi(Object.fromEntries(ids.map((id) => [path(id), slow])))
  const result = await loadTransactions(createSession('t'), ids, range)
  expect(result.ok && Object.keys(result.data.byAccount).sort()).toEqual(ids)
  expect(peak).toBe(3)
})

it('cancels the other accounts when one fails and returns that error', async () => {
  const signals: AbortSignal[] = []
  // fetch gibi: iptal edilince AbortError ile düşer.
  const hang: Handler = (init) =>
    new Promise((_, reject) => {
      signals.push(init.signal!)
      init.signal!.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError')))
    })
  const { calls } = fakeApi({ [path('1')]: hang, [path('2')]: hang, [path('3')]: problem(500, 'internal_error') })
  const result = await loadTransactions(createSession('t'), ids, range)
  expect(result.ok).toBe(false)
  expect(!result.ok && result.error.kind).toBe('http')
  expect(signals.map((signal) => signal.aborted)).toEqual([true, true])
  expect(calls()).toHaveLength(3)
})

it('marks the report incomplete only when a next page really exists past the limit', async () => {
  const page = (n: number, nextCursor?: string) =>
    reply(200, { items: Array.from({ length: 100 }, (_, i) => transaction(`TX-${n}-${i}`)), nextCursor })
  const pages = (last?: string) => [page(1, 'c1'), page(2, 'c2'), page(3, 'c3'), page(4, 'c4'), page(5, last)]
  fakeApi({ [path('1')]: pages() })
  const exact = await loadTransactions(createSession('t'), ['1'], range)
  expect(exact.ok && [exact.data.byAccount['1'].length, exact.data.truncated]).toEqual([500, false])
  fakeApi({ [path('1')]: pages('c5') })
  const more = await loadTransactions(createSession('t'), ['1'], range)
  expect(more.ok && [more.data.byAccount['1'].length, more.data.truncated]).toEqual([500, true])
})

it('drops periods without money movement and compares amounts exactly', () => {
  const row = (periodStart: string, amounts: Partial<Record<'in' | 'out' | 'internalTransfers', string>>) => ({
    periodStart,
    in: '0.00',
    out: '0.00',
    internalTransfers: '0.00',
    count: 0,
    ...amounts,
  })
  const periods = [
    row('2026-12-01', {}),
    row('2026-12-02', { in: '99999999999999.99' }),
    row('2026-12-03', { out: '0.01' }),
    row('2026-12-04', { internalTransfers: '5.00' }),
    row('2026-12-05', { in: '0', out: '0.0' }),
    // Okunamayan tutar gizlenmez.
    row('2026-12-06', { in: 'bozuk' }),
  ]
  expect(activePeriods(periods).map((period) => period.periodStart)).toEqual([
    '2026-12-02',
    '2026-12-03',
    '2026-12-04',
    '2026-12-06',
  ])
  expect(activePeriods([{ periodStart: '2026-12-01', in: '0.00', out: '0.00', count: 0 }])).toEqual([])
})
