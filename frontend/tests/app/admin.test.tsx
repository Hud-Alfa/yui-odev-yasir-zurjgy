import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { endSession, getSessionState, type User } from '../../src/storage/session'
import { deferred, fakeApi, problem, reply } from '../fakeApi'
import { openSignedIn, queryOf } from './signedIn'

const admin: User = { userId: 'u-2', email: 'admin@paysync.example', role: 'Admin' }

const pending = (id: string, firstName: string) => ({
  id,
  customerNumber: `100000000${id}`,
  email: `${firstName.toLowerCase()}@paysync.example`,
  firstName,
  lastName: 'Test',
  phone: '+905551112233',
  status: 'PendingApproval',
  createdAt: '2026-12-01T10:00:00Z',
  version: 1,
})

const page = (items: unknown[], hasNext = false) => reply(200, { items, page: 1, pageSize: 100, hasNext })

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
})

const list = () => screen.findByRole('list', { name: 'Onay bekleyen müşteriler' })

it('lists pending customers oldest first with name, email and registration date', async () => {
  const api = fakeApi({ 'GET /api/v1/customers': page([pending('1', 'Ada'), pending('2', 'Grace')]) })
  openSignedIn('/admin', admin)
  const rows = within(await list()).getAllByRole('listitem')
  expect(rows).toHaveLength(2)
  expect(rows[0]).toHaveTextContent('Ada Test')
  expect(rows[0]).toHaveTextContent('ada@paysync.example')
  expect(rows[0].querySelector('time')).toHaveAttribute('dateTime', '2026-12-01T10:00:00Z')
  expect(queryOf(api.fetch.mock.calls[0])).toEqual({ status: 'PendingApproval', sort: 'createdAt', page: '1', pageSize: '100' })
  // Gösterilmeyen kişisel veri ekrana ve tarayıcı deposuna girmez.
  expect(localStorage.length).toBe(0)
  expect(document.body).not.toHaveTextContent('+905551112233')
})

it('says when more customers wait than one page shows', async () => {
  fakeApi({ 'GET /api/v1/customers': page([pending('1', 'Ada')], true) })
  openSignedIn('/admin', admin)
  expect(await screen.findByText(/En eski 100 kayıt gösteriliyor/)).toBeInTheDocument()
})

it('approves once on a double click and drops the row', async () => {
  const approval = deferred()
  const api = fakeApi({
    'GET /api/v1/customers': page([pending('1', 'Ada'), pending('2', 'Grace')]),
    'POST /api/v1/customers/1/approve': approval.handler,
  })
  const { user } = openSignedIn('/admin', admin)
  await list()
  await user.dblClick(screen.getByRole('button', { name: 'Onayla: Ada Test' }))
  expect(screen.getByRole('button', { name: 'Onaylanıyor' })).toHaveAttribute('aria-disabled', 'true')

  approval.resolve(page([]))
  expect(await screen.findByRole('status')).toHaveTextContent('Ada Test onaylandı.')
  const rows = within(await list()).getAllByRole('listitem')
  expect(rows).toHaveLength(1)
  expect(rows[0]).toHaveTextContent('Grace Test')
  expect(api.calls().filter((call) => call.startsWith('POST'))).toEqual(['POST /api/v1/customers/1/approve'])
})

it('asks for a reason before rejecting and sends it', async () => {
  const api = fakeApi({
    'GET /api/v1/customers': page([pending('1', 'Ada')]),
    'POST /api/v1/customers/1/reject': page([]),
  })
  const { user } = openSignedIn('/admin', admin)
  await list()
  await user.click(screen.getByRole('button', { name: 'Reddet: Ada Test' }))
  const reason = screen.getByRole('textbox', { name: 'Ret gerekçesi' })
  expect(reason).toHaveFocus()
  await user.click(screen.getByRole('button', { name: 'Reddi onayla' }))
  expect(reason).toHaveAccessibleDescription(/Gerekçe yazın\./)
  expect(api.calls()).not.toContain('POST /api/v1/customers/1/reject')

  await user.type(reason, ' Eksik belge ')
  await user.click(screen.getByRole('button', { name: 'Reddi onayla' }))
  expect(await screen.findByRole('heading', { name: 'Onay bekleyen müşteri yok' })).toBeInTheDocument()
  const call = api.fetch.mock.calls.find(([url]) => String(url).endsWith('/reject'))!
  expect(JSON.parse(String(call[1].body))).toEqual({ reason: 'Eksik belge' })
})

it('keeps the row and explains when the email is not verified', async () => {
  fakeApi({
    'GET /api/v1/customers': page([pending('1', 'Ada')]),
    'POST /api/v1/customers/1/approve': problem(422, 'EMAIL_NOT_VERIFIED'),
  })
  const { user } = openSignedIn('/admin', admin)
  await list()
  await user.click(screen.getByRole('button', { name: 'Onayla: Ada Test' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('Ada Test e-posta adresini henüz doğrulamadı')
  expect(screen.getByRole('button', { name: 'Onayla: Ada Test' })).toBeInTheDocument()
})

it('drops a row another admin already decided on', async () => {
  fakeApi({
    'GET /api/v1/customers': page([pending('1', 'Ada')]),
    'POST /api/v1/customers/1/approve': problem(409, 'INVALID_STATE_TRANSITION'),
  })
  const { user } = openSignedIn('/admin', admin)
  await list()
  await user.click(screen.getByRole('button', { name: 'Onayla: Ada Test' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('listeden çıkarıldı')
  expect(screen.queryByRole('list', { name: 'Onay bekleyen müşteriler' })).not.toBeInTheDocument()
})

it('shows loading, a load error and retries', async () => {
  const first = deferred()
  fakeApi({ 'GET /api/v1/customers': [first.handler, page([pending('1', 'Ada')])] })
  const { user } = openSignedIn('/admin', admin)
  expect(await screen.findByRole('status')).toHaveTextContent('Müşteriler yükleniyor')
  first.resolve(problem(503, 'TEMPORARILY_UNAVAILABLE'))
  expect(await screen.findByRole('alert')).toHaveTextContent('Liste yüklenemedi')
  await user.click(screen.getByRole('button', { name: 'Tekrar dene' }))
  expect(within(await list()).getAllByRole('listitem')).toHaveLength(1)
})

it('does not show the admin screen to a customer', async () => {
  const api = fakeApi({})
  const { router } = openSignedIn('/admin')
  await waitFor(() => expect(router.state.location.pathname).toBe('/accounts'))
  expect(screen.queryByRole('heading', { name: 'Onay bekleyen müşteriler' })).not.toBeInTheDocument()
  expect(api.calls()).not.toContain('GET /api/v1/customers')
})
