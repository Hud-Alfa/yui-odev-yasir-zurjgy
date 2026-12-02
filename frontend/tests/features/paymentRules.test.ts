import { expect, it } from 'vitest'
import type { ApiError } from '../../src/api/client'
import { isDefinite, isPinAllowed, keepsPending, parseAmount } from '../../src/features/payments/rules'

it.each(['111111', '123456', '654321', '000000', '12345', '1234567', '12a456', ''])('rejects the PIN %s like PinRules', (pin) => {
  expect(isPinAllowed(pin)).toBe(false)
})

it.each(['135790', '890123', '112233', '123457', '987650'])('accepts the PIN %s', (pin) => {
  expect(isPinAllowed(pin)).toBe(true)
})

it('turns typed amounts into exact API strings without number', () => {
  expect(parseAmount('1250,5')).toBe('1250.50')
  expect(parseAmount(' 10 ')).toBe('10.00')
  expect(parseAmount('12345678901234567,89')).toBe('12345678901234567.89')
  for (const bad of ['0', '0,00', '-5', '1.250,50', '1,234', '01', 'abc', '', '123456789012345678']) {
    expect(parseAmount(bad)).toBeNull()
  }
})

const http = (status: number, code?: string): ApiError => ({ kind: 'http', status, code, fields: [] })

it('treats 401, 409, 429, 5xx and network errors as unknown, except INTEGRITY_CHECK_FAILED', () => {
  for (const error of [http(401), http(409, 'TRANSACTION_IN_PROGRESS'), http(429), http(500, 'INTERNAL_ERROR'), http(503)]) {
    expect(isDefinite(error)).toBe(false)
  }
  expect(isDefinite({ kind: 'network' })).toBe(false)
  expect(isDefinite({ kind: 'invalid' })).toBe(false)
  expect(isDefinite(http(500, 'INTEGRITY_CHECK_FAILED'))).toBe(true)
  expect(isDefinite(http(422, 'INSUFFICIENT_FUNDS'))).toBe(true)
  expect(isDefinite(http(404, 'NOT_FOUND'))).toBe(true)
  expect(keepsPending(http(422, 'PIN_INCORRECT'))).toBe(true)
  expect(keepsPending(http(422, 'PIN_LOCKED'))).toBe(false)
})
