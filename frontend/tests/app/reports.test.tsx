import { screen, within } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { endSession, getSessionState, type User } from '../../src/storage/session'
import { deferred, fakeApi, problem, reply } from '../fakeApi'
import { account, openSignedIn, queryOf } from './signedIn'

const admin: User = { userId: 'u-2', email: 'admin@paysync.example', role: 'Admin' }

const summary = reply(200, { in: '1500.00', out: '250.50', internalTransfers: '75.00' })
const periods = reply(200, [
  { periodStart: '2026-12-01', in: '1000.00', out: '250.50', internalTransfers: '75.00', count: 3 },
  { periodStart: '2026-12-02', in: '500.00', out: '0.00', internalTransfers: '0.00', count: 1 },
])
const stats = reply(200, { pending: 1, succeeded: 4, failed: 1, successRate: 0.8 })

const reportRoutes = {
  'GET /api/v1/reports/summary': summary,
  'GET /api/v1/reports/periods': periods,
  'GET /api/v1/reports/transaction-stats': stats,
}

const callsTo = (api: ReturnType<typeof fakeApi>, path: string) =>
  api.fetch.mock.calls.filter((call) => new URL(String(call[0])).pathname === path).map(queryOf)

beforeEach(() => {
  // Varsayılan aralık İstanbul'daki bugünden gelir.
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-12-02T09:00:00Z'))
})

afterEach(() => {
  vi.useRealTimers()
  const { session } = getSessionState()
  if (session) endSession(session)
})

it('asks the three reports for this month in Istanbul and shows totals, counts and periods', async () => {
  const api = fakeApi(reportRoutes)
  openSignedIn('/admin/reports', admin)

  const money = await screen.findByRole('region', { name: 'Para hareketleri' })
  expect(money).toHaveTextContent('₺1.500,00')
  expect(money).toHaveTextContent('₺250,50')
  expect(money).toHaveTextContent('₺75,00')
  const statsSection = screen.getByRole('region', { name: 'İşlem durumları' })
  expect(statsSection).toHaveTextContent('%80')
  expect(within(statsSection).getByText('Başarılı').nextSibling).toHaveTextContent('4')

  const table = screen.getByRole('table')
  const rows = within(table).getAllByRole('row')
  expect(rows).toHaveLength(3)
  expect(rows[1].querySelector('time')).toHaveAttribute('dateTime', '2026-12-01')

  const range = { from: '2026-12-01', to: '2027-01-01' }
  expect(callsTo(api, '/api/v1/reports/summary')).toEqual([range])
  expect(callsTo(api, '/api/v1/reports/periods')).toEqual([{ ...range, granularity: 'Daily' }])
  expect(callsTo(api, '/api/v1/reports/transaction-stats')).toEqual([range])
  expect(screen.getByRole('link', { name: 'Raporlar' })).toHaveAttribute('aria-current', 'page')
  expect(screen.getByRole('link', { name: 'Müşteriler' })).not.toHaveAttribute('aria-current')
})

it('sends the chosen range with the end day included and the chosen period', async () => {
  const api = fakeApi(reportRoutes)
  const { user } = openSignedIn('/admin/reports', admin)
  await screen.findByRole('table')

  const from = screen.getByLabelText('Başlangıç tarihi')
  const to = screen.getByLabelText('Bitiş tarihi')
  await user.clear(from)
  await user.type(from, '2026-11-01')
  await user.clear(to)
  await user.type(to, '2026-11-30')
  await user.selectOptions(screen.getByLabelText('Dönem'), 'Weekly')
  await user.click(screen.getByRole('button', { name: 'Raporu göster' }))
  await screen.findByRole('table')

  expect(callsTo(api, '/api/v1/reports/periods').at(-1)).toEqual({
    from: '2026-11-01',
    to: '2026-12-01',
    granularity: 'Weekly',
  })
  expect(callsTo(api, '/api/v1/reports/summary').at(-1)).toEqual({ from: '2026-11-01', to: '2026-12-01' })
})

it('stops an end day before the start without asking the server', async () => {
  const api = fakeApi(reportRoutes)
  const { user } = openSignedIn('/admin/reports', admin)
  await screen.findByRole('table')
  const before = api.fetch.mock.calls.length

  const to = screen.getByLabelText('Bitiş tarihi')
  await user.clear(to)
  await user.type(to, '2026-11-15')
  await user.click(screen.getByRole('button', { name: 'Raporu göster' }))

  expect(to).toHaveAccessibleDescription(/Bitiş tarihi başlangıçtan önce olamaz/)
  expect(api.fetch.mock.calls.length).toBe(before)
})

it('shows loading, then the error with a retry that asks again', async () => {
  const slow = deferred()
  const api = fakeApi({
    ...reportRoutes,
    'GET /api/v1/reports/summary': [slow.handler, summary],
  })
  const { user } = openSignedIn('/admin/reports', admin)
  expect(await screen.findByRole('status')).toHaveTextContent('Rapor yükleniyor')

  slow.resolve(problem(422, 'REPORT_RANGE_TOO_LARGE'))
  const alert = await screen.findByRole('alert')
  expect(alert).toHaveTextContent('Rapor yüklenemedi')
  expect(alert).toHaveTextContent('Seçilen tarih aralığı çok uzun.')

  await user.click(within(alert).getByRole('button', { name: 'Tekrar dene' }))
  expect(await screen.findByRole('table')).toBeInTheDocument()
  expect(callsTo(api, '/api/v1/reports/summary')).toHaveLength(2)
})

it('says when the range has no transactions and has no success rate', async () => {
  fakeApi({
    'GET /api/v1/reports/summary': reply(200, { in: '0.00', out: '0.00', internalTransfers: '0.00' }),
    'GET /api/v1/reports/periods': reply(200, []),
    'GET /api/v1/reports/transaction-stats': reply(200, { pending: 0, succeeded: 0, failed: 0 }),
  })
  openSignedIn('/admin/reports', admin)
  expect(await screen.findByText('Bu aralıkta işlem yok.')).toBeInTheDocument()
  expect(screen.getByText('Sonuçlanan işlem yok')).toBeInTheDocument()
})

it('lists only periods with money movement and says so when there are none', async () => {
  fakeApi({
    ...reportRoutes,
    'GET /api/v1/reports/periods': [
      reply(200, [
        { periodStart: '2026-12-01', in: '0.00', out: '0.00', internalTransfers: '0.00', count: 0 },
        { periodStart: '2026-12-02', in: '99999999999999.99', out: '0.00', internalTransfers: '0.00', count: 1 },
        { periodStart: '2026-12-03', in: '0.00', out: '0.00', internalTransfers: '75.00', count: 1 },
      ]),
      reply(200, [{ periodStart: '2026-12-01', in: '0.00', out: '0.00', internalTransfers: '0.00', count: 0 }]),
    ],
  })
  const { user } = openSignedIn('/admin/reports', admin)

  const rows = within(await screen.findByRole('table')).getAllByRole('row').slice(1)
  expect(rows.map((row) => row.querySelector('time')?.getAttribute('dateTime'))).toEqual(['2026-12-02', '2026-12-03'])
  expect(rows[0]).toHaveTextContent('₺99.999.999.999.999,99')
  // Toplamlar özet ucundan gelir, filtreden etkilenmez.
  expect(screen.getByRole('region', { name: 'Para hareketleri' })).toHaveTextContent('₺1.500,00')

  await user.click(screen.getByRole('button', { name: 'Raporu göster' }))
  const periodsSection = await screen.findByRole('region', { name: 'Dönemlere göre' })
  expect(await within(periodsSection).findByText('Bu aralıkta işlem yok.')).toBeInTheDocument()
  expect(screen.queryByRole('table')).not.toBeInTheDocument()
})

it('keeps a customer out of the reports page', async () => {
  const api = fakeApi({ 'GET /api/v1/customers/c-1/accounts': reply(200, [account('1')]) })
  const { router } = openSignedIn('/admin/reports')
  await vi.waitFor(() => expect(router.state.location.pathname).toBe('/accounts'))
  expect(api.calls().some((call) => call.includes('/reports/'))).toBe(false)
  // Müşterinin menüsündeki Raporlar kendi sayfasıdır (K55); yönetici raporuna bağlantı yok.
  for (const link of screen.getAllByRole('link', { name: 'Raporlar' })) expect(link).toHaveAttribute('href', '/reports')
  expect(document.querySelector('a[href="/admin/reports"]')).toBeNull()
})
