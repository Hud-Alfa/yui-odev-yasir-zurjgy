import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { endSession, getSessionState } from '../../src/storage/session'
import { fakeApi, type Handler, problem, reply } from '../fakeApi'
import { account, customer, openSignedIn, transaction } from './signedIn'

const max = '99999999999999999.99'

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
})

function home(accounts: unknown[], extra: Record<string, Handler | Handler[]> = {}) {
  return fakeApi({
    'GET /api/v1/customers/c-1': reply(200, { id: 'c-1', firstName: 'Ada', lastName: 'Lovelace', email: customer.email }),
    'GET /api/v1/customers/c-1/accounts': reply(200, accounts),
    'GET /api/v1/accounts/1/transactions': reply(200, { items: [transaction('TX-1')] }),
    'GET /api/v1/reports/accounts/1/movements': reply(200, {
      openingBalance: '0.00',
      in: '1250.50',
      out: '50.00',
      closingBalance: '1200.50',
      items: [],
    }),
    ...extra,
  })
}

const tile = (name: string) => screen.getByRole('region', { name })
const tileNames = () => screen.getAllByRole('region').map((region) => region.getAttribute('aria-label'))

it('greets by first name and links each card to its detail page', async () => {
  home([account('1', '1250.50'), account('2')])
  const { router, user } = openSignedIn('/accounts')
  expect(await screen.findByRole('heading', { level: 1, name: 'Merhaba, Ada' })).toBeInTheDocument()

  const link = await screen.findByRole('link', { name: /100000000002/ })
  link.focus()
  await user.keyboard('{Enter}')
  expect(router.state.location.pathname).toBe('/accounts/2')
})

it('greets without a name when the profile cannot be read', async () => {
  home([], { 'GET /api/v1/customers/c-1': problem(503, 'TEMPORARILY_UNAVAILABLE') })
  openSignedIn('/accounts')
  expect(await screen.findByRole('heading', { name: 'Henüz hesabınız yok' })).toBeInTheDocument()
  expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(/^Merhaba$/)
})

it('adds the maximum balance of several accounts and shows shares that add up to 100,0', async () => {
  home([account('1', max), account('2', max), account('3', '0.00')])
  openSignedIn('/accounts')
  expect(await within(tile('Toplam bakiye')).findByText('₺199.999.999.999.999.999,98')).toBeInTheDocument()
  expect(within(tile('Toplam bakiye')).getByText(/Listelenen TRY hesaplarındaki bakiyelerin toplamı/)).toBeInTheDocument()

  const shares = within(tile('Hesap dağılımı')).getByRole('list', { name: 'Hesaplara göre bakiye payları' })
  const items = within(shares).getAllByRole('listitem')
  expect(items.map((item) => item.textContent?.match(/%\d+,\d$/)?.[0])).toEqual(['%50,0', '%50,0', '%0,0'])
  expect(items[0]).toHaveTextContent('₺99.999.999.999.999.999,99')
})

it('shows no shares when the total is zero', async () => {
  home([account('1'), account('2')])
  openSignedIn('/accounts')
  expect(await within(tile('Hesap dağılımı')).findByText('Toplam bakiye 0 olduğu için oran gösterilmiyor')).toBeInTheDocument()
  expect(within(tile('Hesap dağılımı')).queryByText(/%/)).not.toBeInTheDocument()
  expect(within(tile('Toplam bakiye')).getByText('₺0,00')).toBeInTheDocument()
})

it('shows this month of the selected account', async () => {
  const api = home([account('1')])
  openSignedIn('/accounts')
  const month = tile('Bu ayın özeti')
  expect(await within(month).findByText('₺1.250,50')).toBeInTheDocument()
  expect(within(month).getByText('₺1.200,50')).toBeInTheDocument()
  expect(month).toHaveTextContent('Hesap no 100000000001')
  const call = api.fetch.mock.calls.find(([url]) => String(url).includes('/movements'))!
  const params = new URL(String(call[0])).searchParams
  // Ayın ilk günü ve sonraki ayın ilk günü (dahil değil), Europe/Istanbul.
  expect(params.get('from')).toMatch(/^\d{4}-\d{2}-01$/)
  expect(params.get('to')).toMatch(/^\d{4}-\d{2}-01$/)
  expect(params.get('from')! < params.get('to')!).toBe(true)
})

it('keeps the page working when one tile fails', async () => {
  home([account('1', '10.00')], { 'GET /api/v1/reports/accounts/1/movements': problem(500, 'INTERNAL_ERROR') })
  openSignedIn('/accounts')
  const month = tile('Bu ayın özeti')
  expect(await within(month).findByRole('button', { name: 'Bu ayın özeti: Tekrar dene' })).toBeInTheDocument()
  expect(within(tile('Son işlemler')).getByRole('link', { name: /Yükleme/ })).toBeInTheDocument()
  expect(screen.getAllByRole('article')).toHaveLength(1)
})

it('explains why a suspended customer cannot open an account', async () => {
  home([account('1')])
  openSignedIn('/accounts', { ...customer, customerStatus: 'Suspended' })
  expect(await screen.findByText(/askıda olduğu için yeni hesap açılamaz/)).toBeInTheDocument()
  expect(screen.queryByRole('button', { name: 'Yeni hesap aç' })).not.toBeInTheDocument()
})

it('moves a tile with the keyboard, announces it and saves only the layout', async () => {
  home([account('1', '1250.50')])
  const { user } = openSignedIn('/accounts')
  await screen.findAllByRole('article')
  await user.click(screen.getByRole('button', { name: 'Düzenle' }))

  const down = screen.getByRole('button', { name: 'Toplam bakiye: Aşağı taşı' })
  down.focus()
  await user.keyboard('{Enter}')
  expect(screen.getByText('Toplam bakiye 3. sıraya taşındı')).toBeInTheDocument()
  expect(screen.getByRole('button', { name: 'Toplam bakiye: Aşağı taşı' })).toHaveFocus()

  await user.click(screen.getByRole('button', { name: 'Son işlemler: Tam genişlik' }))
  await user.click(screen.getByRole('button', { name: 'Hesap kartları: Kaldır' }))
  await user.click(screen.getByRole('button', { name: 'Kaydet' }))

  expect(tileNames()).toEqual(['Hesap dağılımı', 'Toplam bakiye', 'Son işlemler', 'Bu ayın özeti', 'Hızlı işlemler'])
  expect(JSON.parse(localStorage.getItem('paysync.home')!)).toEqual({
    version: 1,
    tiles: [
      { type: 'distribution', width: 'half' },
      { type: 'total', width: 'half' },
      { type: 'recent', width: 'full' },
      { type: 'month', width: 'half' },
      { type: 'quick', width: 'full' },
    ],
  })
  // Tarayıcı deposunda kimlik, bakiye veya işlem yok; yalnızca izinli anahtarlar.
  expect(Object.keys(localStorage).every((key) => ['paysync.theme', 'paysync.home'].includes(key))).toBe(true)
  expect(localStorage.getItem('paysync.home')).not.toMatch(/1250|100000000001|c-1|TX-1|ada@/)
  expect(sessionStorage).toHaveLength(0)
})

it('throws the changes away on cancel and offers an empty state when every tile is removed', async () => {
  home([account('1')])
  const { user } = openSignedIn('/accounts')
  await screen.findAllByRole('article')
  await user.click(screen.getByRole('button', { name: 'Düzenle' }))
  for (const name of ['Hesap kartları', 'Toplam bakiye', 'Hesap dağılımı', 'Son işlemler', 'Bu ayın özeti', 'Hızlı işlemler']) {
    await user.click(screen.getByRole('button', { name: `${name}: Kaldır` }))
  }
  expect(screen.getByRole('heading', { name: 'Ana sayfada kutu yok' })).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Toplam bakiye ekle' }))
  expect(tileNames()).toEqual(['Toplam bakiye'])

  await user.click(screen.getByRole('button', { name: 'Vazgeç' }))
  expect(tileNames()).toHaveLength(6)
  expect(screen.getByRole('button', { name: 'Düzenle' })).toHaveFocus()
  expect(localStorage.getItem('paysync.home')).toBeNull()
})

it.each([
  ['broken', '{"version":'],
  ['old', JSON.stringify({ version: 0, tiles: [] })],
  ['repeated', JSON.stringify({ version: 1, tiles: [{ type: 'total', width: 'half' }, { type: 'total', width: 'half' }] })],
])('opens the default layout when the saved one is %s', async (_, saved) => {
  localStorage.setItem('paysync.home', saved)
  home([account('1')])
  openSignedIn('/accounts')
  await screen.findAllByRole('article')
  expect(tileNames()).toEqual(['Hesap kartları', 'Toplam bakiye', 'Hesap dağılımı', 'Son işlemler', 'Bu ayın özeti', 'Hızlı işlemler'])
})

it('opens a saved layout on the next visit and can go back to the default', async () => {
  localStorage.setItem('paysync.home', JSON.stringify({ version: 1, tiles: [{ type: 'month', width: 'full' }] }))
  home([account('1')])
  const { user } = openSignedIn('/accounts')
  await waitFor(() => expect(tileNames()).toEqual(['Bu ayın özeti']))

  await user.click(screen.getByRole('button', { name: 'Düzenle' }))
  await user.click(screen.getByRole('button', { name: 'Varsayılana dön' }))
  await user.click(screen.getByRole('button', { name: 'Kaydet' }))
  expect(tileNames()).toHaveLength(6)
})
