import { screen, within } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { endSession, getSessionState } from '../../src/storage/session'
import { fakeApi, problem, reply } from '../fakeApi'
import { account, openSignedIn, queryOf, transaction } from './signedIn'

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
})

const now = new Date().toISOString()
const transfer = {
  type: 'Transfer',
  amount: '30.00',
  createdAt: now,
  sourceAccount: { accountNumber: '100000000001' },
  destinationAccount: { accountNumber: '100000000002' },
}

function api(first: unknown[] = [], extra = {}) {
  return fakeApi({
    'GET /api/v1/customers/c-1/accounts': reply(200, [account('1'), account('2')]),
    'GET /api/v1/accounts/1/transactions': first.length
      ? reply(200, { items: first })
      : reply(200, {
          items: [
            transaction('TX-1', { createdAt: now, amount: '100.00' }),
            transaction('TX-T', { ...transfer, direction: 'Debit' }),
            transaction('TX-P', { createdAt: now, status: 'Pending' }),
          ],
        }),
    'GET /api/v1/accounts/2/transactions': reply(200, {
      items: [
        transaction('TX-T', { ...transfer, direction: 'Credit' }),
        transaction('TX-W', { createdAt: now, type: 'Withdrawal', direction: 'Debit', amount: '40.00' }),
      ],
    }),
    ...extra,
  })
}

const stat = (label: string) => screen.getByText(label, { selector: 'dt' }).nextElementSibling

it('adds up every account by default and narrows to one account without a new request', async () => {
  const fake = api()
  const { user } = openSignedIn('/reports')
  expect(await screen.findByRole('heading', { name: 'Para hareketleri' })).toBeInTheDocument()

  // Kendi hesapları arası 30 TL giriş/çıkış sayılmaz, bir kez ayrı yazılır.
  expect(stat('Toplam giriş')).toHaveTextContent('₺100,00')
  expect(stat('Toplam çıkış')).toHaveTextContent('₺40,00')
  expect(stat('Net')).toHaveTextContent('₺60,00')
  expect(stat('Kendi hesaplarım arası')).toHaveTextContent('₺30,00')
  expect(stat('Başarılı')).toHaveTextContent('3')
  expect(stat('Beklemede')).toHaveTextContent('1')
  expect(stat('Başarısız')).toHaveTextContent('0')
  const calls = fake.calls().length

  await user.selectOptions(screen.getByLabelText('Hesap'), 'Hesap no 100000000002')
  expect(stat('Toplam giriş')).toHaveTextContent('₺30,00')
  expect(stat('Toplam çıkış')).toHaveTextContent('₺40,00')
  expect(stat('Net')).toHaveTextContent('−₺10,00')
  expect(fake.calls()).toHaveLength(calls)
})

it('sends the chosen range as Istanbul instants and shows the period table', async () => {
  const fake = api()
  const { user } = openSignedIn('/reports')
  await screen.findByRole('heading', { name: 'Para hareketleri' })

  await user.selectOptions(screen.getByLabelText('Dönem'), 'Özel aralık')
  await user.clear(screen.getByLabelText('Başlangıç tarihi'))
  await user.type(screen.getByLabelText('Başlangıç tarihi'), '2026-11-01')
  await user.clear(screen.getByLabelText('Bitiş tarihi'))
  await user.type(screen.getByLabelText('Bitiş tarihi'), '2026-11-30')
  await user.selectOptions(screen.getByLabelText('Gruplama'), 'Aylık')
  await user.click(screen.getByRole('button', { name: 'Raporu göster' }))

  // İşlemler bugüne ait; kasımda hareketli dönem yok, tablo yerine boş durum görünür.
  expect(await screen.findByText('Bu aralıkta işlem yok.')).toBeInTheDocument()
  expect(screen.queryByRole('table', { name: 'Dönemlere göre giriş ve çıkış' })).not.toBeInTheDocument()
  const last = fake.fetch.mock.calls.filter(([url]) => String(url).includes('/accounts/1/transactions')).at(-1)!
  expect(queryOf(last)).toMatchObject({ from: '2026-11-01T00:00:00+03:00', to: '2026-12-01T00:00:00+03:00' })
})

it('lists only the days with money movement', async () => {
  api([transaction('TX-B', { createdAt: now, amount: '99999999999999.99' })])
  openSignedIn('/reports')
  const table = await screen.findByRole('table', { name: 'Dönemlere göre giriş ve çıkış' })
  // Bu ayın günlük raporu: yalnızca bugünün satırı kalır.
  const rows = within(table).getAllByRole('row').slice(1)
  expect(rows).toHaveLength(1)
  expect(rows[0]).toHaveTextContent('₺99.999.999.999.999,99')
  expect(stat('Toplam giriş')).toHaveTextContent('₺99.999.999.999.999,99')
})

it('rejects a range longer than 366 days before sending', async () => {
  const fake = api()
  const { user } = openSignedIn('/reports')
  await screen.findByRole('heading', { name: 'Para hareketleri' })
  const calls = fake.calls().length
  await user.selectOptions(screen.getByLabelText('Dönem'), 'Özel aralık')
  await user.clear(screen.getByLabelText('Başlangıç tarihi'))
  await user.type(screen.getByLabelText('Başlangıç tarihi'), '2025-01-01')
  await user.clear(screen.getByLabelText('Bitiş tarihi'))
  await user.type(screen.getByLabelText('Bitiş tarihi'), '2026-11-30')
  await user.click(screen.getByRole('button', { name: 'Raporu göster' }))
  expect(screen.getByText('Aralık en çok 366 gün olabilir')).toBeInTheDocument()
  expect(fake.calls()).toHaveLength(calls)
})

it('stops at the per-account limit and says the report is incomplete', async () => {
  const page = (n: number) =>
    reply(200, {
      items: Array.from({ length: 100 }, (_, i) => transaction(`TX-${n}-${i}`, { createdAt: now, amount: '1.00' })),
      nextCursor: `c${n}`,
    })
  const fake = api([], { 'GET /api/v1/accounts/1/transactions': [page(1), page(2), page(3), page(4), page(5), page(6)] })
  openSignedIn('/reports')
  expect(await screen.findByText(/en yeni 500 işlem kullanıldı/)).toBeInTheDocument()
  expect(fake.calls().filter((call) => call === 'GET /api/v1/accounts/1/transactions')).toHaveLength(5)
  expect(stat('Toplam giriş')).toHaveTextContent('₺500,00')
})

it('offers a retry when the transactions cannot be read', async () => {
  api([], { 'GET /api/v1/accounts/2/transactions': [problem(503, 'TEMPORARILY_UNAVAILABLE'), reply(200, { items: [] })] })
  const { user } = openSignedIn('/reports')
  expect(await screen.findByRole('alert')).toHaveTextContent('Rapor yüklenemedi')
  await user.click(screen.getByRole('button', { name: 'Tekrar dene' }))
  expect(await screen.findByRole('heading', { name: 'Para hareketleri' })).toBeInTheDocument()
})
