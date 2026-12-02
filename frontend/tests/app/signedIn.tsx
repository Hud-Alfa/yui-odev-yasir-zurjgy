import { render } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { routes } from '../../src/app/routes'
import { activateSession, createSession, type User } from '../../src/storage/session'

export const customer: User = { userId: 'u-1', email: 'ada@paysync.example', role: 'Customer', customerId: 'c-1', customerStatus: 'Active' }

export const account = (id: string, balance = '0.00', status = 'Active') => ({
  id,
  accountNumber: `10000000000${id}`,
  currency: 'TRY',
  balance,
  status,
  createdAt: '2026-12-01T10:00:00Z',
})

export const transaction = (reference: string, extra: Record<string, unknown> = {}) => ({
  reference,
  type: 'Deposit',
  status: 'Succeeded',
  direction: 'Credit',
  amount: '100.00',
  currency: 'TRY',
  createdAt: '2026-12-01T10:00:00Z',
  balanceAfter: '100.00',
  destinationAccount: { accountNumber: '100000000001' },
  ...extra,
})

/** Girişi atlayıp oturumu doğrudan açar; giriş akışı flows.test.tsx'te sınanıyor. */
export function openSignedIn(path: string, user: User = customer) {
  activateSession(createSession('token-a'), user)
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  render(<RouterProvider router={router} />)
  return { router, user: userEvent.setup() }
}

/** fetch'e giden adresin sorgu parametreleri. */
export const queryOf = (call: unknown[]) => Object.fromEntries(new URL(String(call[0])).searchParams)
