import { expect, it } from 'vitest'
import { formatAmount } from '../../src/components/Amount/formatAmount'

it.each([
  ['0.00', '₺0,00'],
  ['1250.50', '₺1.250,50'],
  ['99999999999999999.99', '₺99.999.999.999.999.999,99'],
])('formats %s without losing a digit', (amount, expected) => {
  expect(formatAmount(amount)).toBe(expected)
})

it.each(['', '1250.5', '1e3', '-1.00'])('does not guess the value of "%s"', (amount) => {
  expect(formatAmount(amount)).toBeNull()
})
