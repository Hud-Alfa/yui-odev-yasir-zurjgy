import { screen, within } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { endSession, getSessionState } from '../../src/storage/session'
import { startTheme } from '../../src/storage/theme'
import { fakeApi, type Handler, problem, reply } from '../fakeApi'
import { account, customer, openSignedIn, queryOf, transaction } from './signedIn'

const max = '99999999999999999.99'
const now = new Date().toISOString()

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
  localStorage.clear()
})

function home(accounts: unknown[], extra: Record<string, Handler | Handler[]> = {}) {
  return fakeApi({
    'GET /api/v1/customers/c-1': reply(200, { id: 'c-1', firstName: 'Ada', lastName: 'Lovelace', email: customer.email }),
    'GET /api/v1/customers/c-1/accounts': reply(200, accounts),
    'GET /api/v1/accounts/1/transactions': reply(200, { items: [transaction('TX-1', { createdAt: now })] }),
    'GET /api/v1/accounts/2/transactions': reply(200, { items: [] }),
    ...extra,
  })
}

const panel = (name: string) => screen.getByRole('region', { name })

it('greets by first name and links each card to its detail page', async () => {
  home([account('1', '1250.50'), account('2')])
  const { router, user } = openSignedIn('/accounts')
  expect(screen.getByRole('heading', { level: 1, name: 'Genel bakış' })).toBeInTheDocument()
  expect(await screen.findByText('Merhaba, Ada')).toBeInTheDocument()

  const link = await screen.findByRole('link', { name: /100000000002/ })
  link.focus()
  await user.keyboard('{Enter}')
  expect(router.state.location.pathname).toBe('/accounts/2')
})

it('greets without a name when the profile cannot be read', async () => {
  home([], { 'GET /api/v1/customers/c-1': problem(503, 'TEMPORARILY_UNAVAILABLE') })
  openSignedIn('/accounts')
  expect(await screen.findByRole('heading', { name: 'Henüz hesabınız yok' })).toBeInTheDocument()
  expect(screen.getByText(/^Merhaba$/)).toBeInTheDocument()
  expect(within(panel('Son işlemler')).getByText('Henüz hesap yok')).toBeInTheDocument()
})

it('adds the maximum balance of every account and narrows to one account on request', async () => {
  home([account('1', max), account('2', max), account('3', '0.00')], {
    'GET /api/v1/accounts/3/transactions': reply(200, { items: [] }),
  })
  const { user } = openSignedIn('/accounts')
  expect(await screen.findByText('₺199.999.999.999.999.999,98')).toBeInTheDocument()
  expect(screen.getByText('Toplam bakiye')).toBeInTheDocument()

  await user.selectOptions(screen.getByLabelText('Gösterilen hesap'), 'Hesap no 100000000003')
  expect(screen.queryByText('Toplam bakiye')).not.toBeInTheDocument()
  expect(screen.queryByText('₺199.999.999.999.999.999,98')).not.toBeInTheDocument()
  // Son işlemler de seçilen hesaba daralır.
  expect(within(panel('Son işlemler')).getByText('Son 6 ayda işlem yok')).toBeInTheDocument()
})

it('reads six months of every account and lists the newest transactions of all accounts', async () => {
  const api = home([account('1'), account('2')], {
    'GET /api/v1/accounts/2/transactions': reply(200, {
      items: [transaction('TX-2', { createdAt: now, direction: 'Debit', type: 'Withdrawal', amount: '40.00' })],
    }),
  })
  openSignedIn('/accounts')
  const recent = panel('Son işlemler')
  expect(await within(recent).findByRole('link', { name: /TX-2/ })).toBeInTheDocument()
  expect(within(recent).getByRole('link', { name: /TX-1/ })).toBeInTheDocument()

  const calls = api.fetch.mock.calls.filter(([url]) => String(url).includes('/transactions'))
  expect(calls).toHaveLength(2)
  const query = queryOf(calls[0])
  expect(query.from).toMatch(/^\d{4}-\d{2}-01T00:00:00\+03:00$/)
  expect(query.sort).toBe('-createdAt')
  expect(query.limit).toBe('100')

  // Grafiğin verisi ekran okuyucuya tablo olarak verilir; 6 ay satırı.
  const table = within(panel('Gelir ve gider')).getByRole('table', { name: 'Gelir ve gider' })
  expect(within(table).getAllByRole('row')).toHaveLength(7)
})

it('keeps the page working when the transactions fail and retries them', async () => {
  const api = home([account('1', '10.00')], {
    'GET /api/v1/accounts/1/transactions': [problem(500, 'INTERNAL_ERROR'), reply(200, { items: [] })],
  })
  const { user } = openSignedIn('/accounts')
  const retry = await within(panel('Gelir ve gider')).findByRole('button', { name: 'Gelir ve gider: Tekrar dene' })
  expect(screen.getAllByRole('article')).toHaveLength(1)
  await user.click(retry)
  expect(await within(panel('Son işlemler')).findByText('Son 6 ayda işlem yok')).toBeInTheDocument()
  expect(api.calls().filter((call) => call.endsWith('/transactions'))).toHaveLength(2)
})

it('opens the new account step from the shortcut', async () => {
  home([account('1')])
  const { user } = openSignedIn('/accounts')
  await screen.findAllByRole('article')
  await user.click(within(panel('Kısayollar')).getByRole('button', { name: 'Yeni hesap' }))
  expect(screen.getByRole('button', { name: 'Hesabı aç' })).toHaveFocus()
})

it('explains why a suspended customer cannot open an account', async () => {
  home([account('1')])
  openSignedIn('/accounts', { ...customer, customerStatus: 'Suspended' })
  expect(await screen.findByText(/askıda olduğu için yeni hesap açılamaz/)).toBeInTheDocument()
  expect(screen.queryByRole('button', { name: 'Yeni hesap aç' })).not.toBeInTheDocument()
  expect(within(panel('Kısayollar')).queryByRole('button', { name: 'Yeni hesap' })).not.toBeInTheDocument()
})

it('removes the old saved layout at start and stores nothing but the allowed keys', async () => {
  localStorage.setItem('paysync.home', JSON.stringify({ version: 1, tiles: [{ type: 'month', width: 'full' }] }))
  startTheme()()
  expect(localStorage.getItem('paysync.home')).toBeNull()
  home([account('1', '1250.50')])
  openSignedIn('/accounts')
  await screen.findAllByRole('article')
  expect(screen.queryByRole('button', { name: 'Düzenle' })).not.toBeInTheDocument()
  for (const name of ['Gelir ve gider', 'Kısayollar', 'Son işlemler']) expect(panel(name)).toBeInTheDocument()
  expect(Object.keys(localStorage).filter((key) => !['paysync.theme', 'paysync.sidebar'].includes(key))).toEqual([])
})

it('keeps the panel short: a few recent items, cards for shortcuts and a keyboard-scrollable strip', async () => {
  const items = ['TX-A', 'TX-B', 'TX-C', 'TX-D'].map((reference) => transaction(reference, { createdAt: now }))
  home([account('1'), account('2')], { 'GET /api/v1/accounts/1/transactions': reply(200, { items }) })
  openSignedIn('/accounts')
  const recent = panel('Son işlemler')
  await within(recent).findAllByRole('link', { name: /TX-/ })
  expect(within(recent).getAllByRole('link', { name: /TX-/ })).toHaveLength(3)
  expect(within(recent).getByRole('link', { name: 'Tümünü gör' })).toHaveAttribute('href', '/history')

  const transfer = within(panel('Kısayollar')).getByRole('link', { name: 'Para gönder' })
  expect(transfer).toHaveAttribute('href', '/payments/transfer')
  expect(transfer).toHaveAccessibleDescription('Başka hesaba')
  expect(within(panel('Kısayollar')).getByRole('link', { name: 'Raporlar' })).toHaveAttribute('href', '/reports')

  expect(screen.getByRole('list', { name: 'Hesaplar' })).toHaveAttribute('tabindex', '0')
  // Grafik kutusu kaymaz; odak durağı olmamalı.
  expect(panel('Gelir ve gider')).not.toHaveAttribute('tabindex')
  expect(within(recent).getByRole('group', { name: 'Son işlemler' })).toHaveAttribute('tabindex', '0')
})
