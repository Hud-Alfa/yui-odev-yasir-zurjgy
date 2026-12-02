import { screen, within } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { endSession, getSessionState } from '../../src/storage/session'
import { deferred, fakeApi, type Handler, problem, reply } from '../fakeApi'
import { account, openSignedIn, queryOf } from './signedIn'

const movement = (reference: string, direction = 'Credit') => ({
  accountVersion: 1,
  reference,
  type: 'Deposit',
  direction,
  amount: '100.00',
  currency: 'TRY',
  balanceAfter: '100.00',
  postedAt: '2026-12-01T10:00:00Z',
})

const movementPage = (items: unknown[], nextCursor?: string) =>
  reply(200, { openingBalance: '0.00', in: '1250.50', out: '50.00', closingBalance: '1200.50', items, nextCursor })

const path = '/api/v1/reports/accounts/1/movements'

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-12-02T09:00:00Z'))
})

afterEach(() => {
  vi.useRealTimers()
  const { session } = getSessionState()
  if (session) endSession(session)
})

async function openMovements(movements: Handler | Handler[]) {
  const api = fakeApi({
    'GET /api/v1/accounts/1': reply(200, account('1', '1200.50')),
    'GET /api/v1/accounts/1/transactions': reply(200, { items: [] }),
    [`GET ${path}`]: movements,
  })
  const { user } = openSignedIn('/accounts/1')
  const toggle = await screen.findByRole('button', { name: 'Raporu aç' })
  // Kapalıyken istek gitmez.
  expect(api.calls()).not.toContain(`GET ${path}`)
  await user.click(toggle)
  expect(screen.getByRole('button', { name: 'Raporu kapat' })).toHaveAttribute('aria-expanded', 'true')
  const calls = () => api.fetch.mock.calls.filter((call) => new URL(String(call[0])).pathname === path).map(queryOf)
  return { api, user, calls }
}

it('lists this month with its totals and loads the next page with the same range', async () => {
  const { user, calls } = await openMovements([movementPage([movement('T-1')], 'next-1'), movementPage([movement('T-2', 'Debit')])])
  const list = await screen.findByRole('list', { name: 'Hareketler' })
  expect(within(list).getAllByRole('listitem')).toHaveLength(1)
  const section = screen.getByRole('region', { name: 'Hesap hareketleri' })
  expect(section).toHaveTextContent('₺1.250,50')
  expect(section).toHaveTextContent('₺1.200,50')

  await user.click(screen.getByRole('button', { name: 'Daha fazla yükle' }))
  await vi.waitFor(() => expect(within(list).getAllByRole('listitem')).toHaveLength(2))
  expect(screen.queryByRole('button', { name: 'Daha fazla yükle' })).not.toBeInTheDocument()
  expect(calls()).toEqual([
    { from: '2026-12-01', to: '2027-01-01', limit: '20' },
    { from: '2026-12-01', to: '2027-01-01', limit: '20', cursor: 'next-1' },
  ])
})

it('asks again with the chosen days and says when there is nothing', async () => {
  const { user, calls } = await openMovements([movementPage([movement('T-1')]), movementPage([])])
  await screen.findByRole('list', { name: 'Hareketler' })
  const section = screen.getByRole('region', { name: 'Hesap hareketleri' })
  const from = within(section).getByLabelText('Başlangıç tarihi')
  const to = within(section).getByLabelText('Bitiş tarihi')
  await user.clear(from)
  await user.type(from, '2026-11-01')
  await user.clear(to)
  await user.type(to, '2026-11-30')
  await user.click(within(section).getByRole('button', { name: 'Göster' }))
  expect(await within(section).findByText('Bu aralıkta hesaba geçen işlem yok.')).toBeInTheDocument()
  expect(calls().at(-1)).toEqual({ from: '2026-11-01', to: '2026-12-01', limit: '20' })
})

it('shows loading, then the error with a retry', async () => {
  const slow = deferred()
  const { user } = await openMovements([slow.handler, movementPage([movement('T-1')])])
  const section = screen.getByRole('region', { name: 'Hesap hareketleri' })
  expect(within(section).getByText('Hareketler yükleniyor')).toBeInTheDocument()
  slow.resolve(problem(422, 'REPORT_RANGE_TOO_LARGE'))
  expect(await within(section).findByText('Hareketler yüklenemedi')).toBeInTheDocument()
  await user.click(within(section).getByRole('button', { name: 'Tekrar dene' }))
  expect(await within(section).findByRole('list', { name: 'Hareketler' })).toBeInTheDocument()
})
