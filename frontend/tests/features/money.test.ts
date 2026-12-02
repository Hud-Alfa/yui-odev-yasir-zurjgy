import { expect, it } from 'vitest'
import { summarize } from '../../src/features/home/balances'
import { formatShare, fromKurus, shares, toKurus } from '../../src/features/money'

const max = '99999999999999999.99'
const account = (id: string, balance: string, currency = 'TRY') => ({ id, accountNumber: `1000${id}`, currency, balance })

it('adds the numeric(19,2) maximum over several accounts without losing a kuruş', () => {
  const summary = summarize([account('1', max), account('2', max), account('3', '0.01')])!
  expect(summary.total).toBe('199999999999999999.99')
  expect(fromKurus(toKurus(max)!)).toBe(max)
})

it('gives shares that add up to exactly 100,0 with the largest remainder method', () => {
  const units = shares([1n, 1n, 1n])!
  expect(units).toEqual([334, 333, 333])
  expect(units.map(formatShare)).toEqual(['%33,4', '%33,3', '%33,3'])

  const big = shares([toKurus(max)!, toKurus(max)!, 1n])!
  expect(big.reduce((sum, value) => sum + value, 0)).toBe(1000)
  expect(big).toEqual([500, 500, 0])
})

it('shows no shares when the total is zero', () => {
  expect(shares([0n, 0n])).toBeNull()
  const summary = summarize([account('1', '0.00'), account('2', '0.00')])!
  expect(summary.total).toBe('0.00')
  expect(summary.hasShares).toBe(false)
})

it('adds only TRY accounts and refuses a malformed amount', () => {
  expect(summarize([account('1', '10.00'), account('2', '5.00', 'USD')])!.total).toBe('10.00')
  expect(summarize([account('1', '1e3')])).toBeNull()
})
