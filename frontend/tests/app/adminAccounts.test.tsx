import { screen, within } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { endSession, getSessionState, type User } from '../../src/storage/session'
import { deferred, fakeApi, type Handler, problem, reply } from '../fakeApi'
import { account, openSignedIn } from './signedIn'

const admin: User = { userId: 'u-2', email: 'admin@paysync.example', role: 'Admin' }

const activeCustomer = {
  id: '1',
  email: 'ada@paysync.example',
  firstName: 'Ada',
  lastName: 'Test',
  status: 'Active',
  createdAt: '2026-12-01T10:00:00Z',
}
const page = (items: unknown[]) => reply(200, { items, page: 1, pageSize: 100, hasNext: false })

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
})

async function openAccounts(routes: Record<string, Handler | Handler[]>) {
  const api = fakeApi({ 'GET /api/v1/customers': [page([]), page([activeCustomer])], ...routes })
  const { user } = openSignedIn('/admin', admin)
  await screen.findByRole('heading', { name: 'Onay bekleyen müşteri yok' })
  await user.click(screen.getByRole('tab', { name: 'Onaylı' }))
  const toggle = await screen.findByRole('button', { name: 'Hesaplar: Ada Test' })
  expect(toggle).toHaveAttribute('aria-expanded', 'false')
  await user.click(toggle)
  expect(toggle).toHaveAttribute('aria-expanded', 'true')
  return { api, user }
}

it('makes an account passive with a reason after a confirm step and then active again', async () => {
  const { api, user } = await openAccounts({
    'GET /api/v1/customers/1/accounts': reply(200, [account('1', '250.00'), account('2', '0.00', 'Closed')]),
    'PATCH /api/v1/accounts/1/status': [
      reply(200, account('1', '250.00', 'Passive')),
      reply(200, account('1', '250.00', 'Active')),
    ],
  })
  const list = await screen.findByRole('list', { name: 'Ada Test hesapları' })
  const rows = within(list).getAllByRole('listitem')
  expect(rows[0]).toHaveTextContent('₺250,00')
  expect(rows[0]).toHaveTextContent('Aktif')
  // Kapalı hesabın durumu buradan değişmez.
  expect(within(rows[1]).queryByRole('button')).not.toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: 'Pasif yap: 100000000001' }))
  const reason = screen.getByRole('textbox', { name: 'Pasif yapma gerekçesi' })
  expect(reason).toHaveFocus()
  await user.click(screen.getByRole('button', { name: 'Pasif yapmayı onayla' }))
  expect(reason).toHaveAccessibleDescription(/Gerekçe yazın\./)
  expect(api.calls()).not.toContain('PATCH /api/v1/accounts/1/status')

  await user.type(reason, 'Müşteri talebi')
  await user.click(screen.getByRole('button', { name: 'Pasif yapmayı onayla' }))
  expect(await screen.findByText('100000000001 pasif yapıldı.')).toBeInTheDocument()
  expect(within(list).getAllByRole('listitem')[0]).toHaveTextContent('Pasif')

  await user.click(screen.getByRole('button', { name: 'Aktif yap: 100000000001' }))
  await user.type(screen.getByRole('textbox', { name: 'Aktif yapma gerekçesi' }), 'Talep geri alındı')
  await user.click(screen.getByRole('button', { name: 'Aktif yapmayı onayla' }))
  expect(await screen.findByText('100000000001 aktif yapıldı.')).toBeInTheDocument()

  const bodies = api.fetch.mock.calls
    .filter(([, init]) => init.method === 'PATCH')
    .map(([, init]) => JSON.parse(String(init.body)))
  expect(bodies).toEqual([
    { status: 'Passive', reason: 'Müşteri talebi' },
    { status: 'Active', reason: 'Talep geri alındı' },
  ])
})

it('reloads the accounts when another admin already changed the status', async () => {
  const { api, user } = await openAccounts({
    'GET /api/v1/customers/1/accounts': [reply(200, [account('1')]), reply(200, [account('1', '0.00', 'Passive')])],
    'PATCH /api/v1/accounts/1/status': problem(409, 'INVALID_STATE_TRANSITION'),
  })
  await user.click(await screen.findByRole('button', { name: 'Pasif yap: 100000000001' }))
  await user.type(screen.getByRole('textbox', { name: 'Pasif yapma gerekçesi' }), 'Kontrol')
  await user.click(screen.getByRole('button', { name: 'Pasif yapmayı onayla' }))
  expect(await screen.findByText(/başka bir işlemle değişmiş/)).toBeInTheDocument()
  expect(await screen.findByRole('button', { name: 'Aktif yap: 100000000001' })).toBeInTheDocument()
  expect(api.calls().filter((call) => call === 'GET /api/v1/customers/1/accounts')).toHaveLength(2)
})

it('shows loading, a load error with retry, and the empty state', async () => {
  const slow = deferred()
  const { user } = await openAccounts({
    'GET /api/v1/customers/1/accounts': [slow.handler, reply(200, [])],
  })
  expect(screen.getByText('Hesaplar yükleniyor')).toBeInTheDocument()
  slow.resolve(problem(503, 'TEMPORARILY_UNAVAILABLE'))
  expect(await screen.findByText('Hesaplar yüklenemedi')).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Tekrar dene' }))
  expect(await screen.findByText('Bu müşterinin hesabı yok.')).toBeInTheDocument()
})
