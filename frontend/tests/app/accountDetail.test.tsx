import { act, screen, within } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { endSession, getSessionState } from '../../src/storage/session'
import { deferred, fakeApi, type Handler, problem, reply } from '../fakeApi'
import { account, openSignedIn, queryOf, transaction } from './signedIn'

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
})

const history = 'GET /api/v1/accounts/1/transactions'

function detail(pages: Handler | Handler[]) {
  return fakeApi({ 'GET /api/v1/accounts/1': reply(200, account('1', '1250.50', 'Passive')), [history]: pages })
}

const historyCalls = (api: ReturnType<typeof fakeApi>) =>
  api.fetch.mock.calls.filter(([url]) => String(url).includes('/transactions')).map(queryOf)
const rows = () => within(screen.getByRole('list', { name: 'İşlemler' })).getAllByRole('link')

it('shows the card, number, balance and status of the account', async () => {
  detail(reply(200, { items: [] }))
  openSignedIn('/accounts/1')
  const card = await screen.findByRole('article', { name: /100000000001/ })
  expect(card).toHaveTextContent('₺1.250,50')
  expect(within(card).getByText('Pasif')).toBeInTheDocument()
  expect(await screen.findByRole('heading', { name: 'İşlem yok' })).toBeInTheDocument()
})

it.each([
  [404, 'NOT_FOUND'],
  [400, 'VALIDATION_FAILED'],
])('says only "not found" for a %i answer and asks for no history', async (status, code) => {
  const api = fakeApi({ 'GET /api/v1/accounts/x': problem(status, code) })
  openSignedIn('/accounts/x')
  expect(await screen.findByRole('alert')).toHaveTextContent('Hesap bulunamadı')
  expect(screen.queryByText('Server title')).not.toBeInTheDocument()
  expect(api.calls()).toEqual(['GET /api/v1/accounts/x'])
})

it('loads the next page with the cursor and keeps direction and status readable as text', async () => {
  const api = detail([
    reply(200, { items: [transaction('TX-2')], nextCursor: 'next-1' }),
    reply(200, {
      items: [transaction('TX-1', { type: 'Transfer', direction: 'Debit', status: 'Failed', balanceAfter: undefined })],
    }),
  ])
  const { user } = openSignedIn('/accounts/1')
  expect(await screen.findByRole('link', { name: /Yükleme · Gelen.*Başarılı/ })).toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: 'Daha fazla yükle' }))
  expect(await screen.findByRole('link', { name: /Transfer · Giden.*Başarısız/ })).toHaveFocus()
  expect(rows()).toHaveLength(2)
  expect(screen.queryByRole('button', { name: 'Daha fazla yükle' })).not.toBeInTheDocument()
  expect(screen.getByText('1 işlem daha yüklendi')).toBeInTheDocument()
  expect(historyCalls(api)).toEqual([
    { sort: '-createdAt', limit: '20' },
    { sort: '-createdAt', limit: '20', cursor: 'next-1' },
  ])
})

it('sends the filters and the sort in the form the API expects', async () => {
  const api = detail(reply(200, { items: [] }))
  const { user } = openSignedIn('/accounts/1')
  await screen.findByRole('heading', { name: 'İşlem yok' })

  await user.type(screen.getByLabelText(/Başlangıç tarihi/), '2026-12-01')
  await user.type(screen.getByLabelText(/Bitiş tarihi/), '2026-12-01')
  await user.selectOptions(screen.getByLabelText('Tür'), 'Transfer')
  await user.type(screen.getByLabelText(/En az tutar/), '10,50')
  await user.type(screen.getByLabelText(/En çok tutar/), '99')
  await user.selectOptions(screen.getByLabelText('Sıralama'), 'Tutar, büyükten küçüğe')
  await user.click(screen.getByRole('button', { name: 'Filtrele' }))

  await screen.findByRole('heading', { name: 'İşlem yok' })
  expect(historyCalls(api).at(-1)).toEqual({
    from: '2026-12-01T00:00:00+03:00',
    to: '2026-12-02T00:00:00+03:00',
    type: 'Transfer',
    minAmount: '10.50',
    maxAmount: '99',
    sort: '-amount',
    limit: '20',
  })
  // Saat farkındaki + adreste kodlanmış gider.
  expect(String(api.fetch.mock.calls.at(-1)![0])).toContain('%2B03%3A00')
})

it('ties a validation error to its field, both before sending and from the server', async () => {
  const api = detail([reply(200, { items: [] }), problem(400, 'VALIDATION_FAILED', { errors: { minAmount: ['bad'] } })])
  const { user } = openSignedIn('/accounts/1')
  await screen.findByRole('heading', { name: 'İşlem yok' })

  await user.type(screen.getByLabelText(/En az tutar/), 'abc')
  await user.click(screen.getByRole('button', { name: 'Filtrele' }))
  expect(screen.getByLabelText(/En az tutar/)).toHaveAccessibleDescription(/en çok 2 kuruş hanesiyle/)
  expect(historyCalls(api)).toHaveLength(1)

  await user.clear(screen.getByLabelText(/En az tutar/))
  await user.type(screen.getByLabelText(/En az tutar/), '5')
  await user.click(screen.getByRole('button', { name: 'Filtrele' }))
  expect(await screen.findByRole('alert')).toHaveTextContent('Gönderilen bilgiler geçersiz')
  expect(screen.getByLabelText(/En az tutar/)).toHaveAttribute('aria-invalid', 'true')
})

it('does not let an older answer replace the list of newer filters', async () => {
  const old = deferred()
  detail([old.handler, reply(200, { items: [transaction('TX-NEW')] })])
  const { user } = openSignedIn('/accounts/1')
  await screen.findByRole('status')

  await user.selectOptions(screen.getByLabelText('Sıralama'), 'Eskiden yeniye')
  await user.click(screen.getByRole('button', { name: 'Filtrele' }))
  expect(await screen.findByRole('link', { name: /TX-NEW/ })).toBeInTheDocument()

  await act(async () => old.resolve(reply(200, { items: [transaction('TX-OLD')] })))
  expect(rows()).toHaveLength(1)
  expect(screen.queryByText(/TX-OLD/)).not.toBeInTheDocument()
})

it('drops a next page that answers after the filters changed', async () => {
  const late = deferred()
  detail([
    reply(200, { items: [transaction('TX-A')], nextCursor: 'next-1' }),
    late.handler,
    reply(200, { items: [transaction('TX-B')] }),
  ])
  const { user } = openSignedIn('/accounts/1')
  await user.click(await screen.findByRole('button', { name: 'Daha fazla yükle' }))
  await user.selectOptions(screen.getByLabelText('Tür'), 'Deposit')
  await user.click(screen.getByRole('button', { name: 'Filtrele' }))
  expect(await screen.findByRole('link', { name: /TX-B/ })).toBeInTheDocument()

  await act(async () => late.resolve(reply(200, { items: [transaction('TX-LATE')] })))
  expect(screen.queryByText(/TX-LATE/)).not.toBeInTheDocument()
  expect(rows()).toHaveLength(1)
})

it('offers a retry after a failed page', async () => {
  detail([problem(503, 'TEMPORARILY_UNAVAILABLE'), reply(200, { items: [transaction('TX-1')] })])
  const { user } = openSignedIn('/accounts/1')
  expect(await screen.findByRole('alert')).toHaveTextContent('Hizmet geçici olarak kullanılamıyor')
  await user.click(screen.getByRole('button', { name: 'Tekrar dene' }))
  expect(await screen.findByRole('link', { name: /TX-1/ })).toBeInTheDocument()
})

it('opens the transaction from its row and shows its details', async () => {
  fakeApi({
    'GET /api/v1/accounts/1': reply(200, account('1')),
    [history]: reply(200, { items: [transaction('TX-1')] }),
    'GET /api/v1/transactions/TX-1': reply(200, {
      ...transaction('TX-1', { type: 'Transfer', description: '<b>kira</b>' }),
      sourceAccount: { accountNumber: '100000000009', maskedName: 'B*** K***' },
    }),
  })
  const { router, user } = openSignedIn('/accounts/1')
  await user.click(await screen.findByRole('link', { name: /TX-1/ }))

  expect(await screen.findByRole('heading', { name: 'İşlem detayı' })).toBeInTheDocument()
  expect(router.state.location.pathname).toBe('/transactions/TX-1')
  expect(await screen.findByText('TX-1')).toBeInTheDocument()
  expect(screen.getByText('Transfer')).toBeInTheDocument()
  expect(screen.getByText('100000000009 · B*** K***')).toBeInTheDocument()
  // Açıklama metin olarak yazılır, HTML olarak işlenmez.
  expect(screen.getByText('<b>kira</b>')).toBeInTheDocument()

  await user.click(screen.getByRole('button', { name: 'Geri dön' }))
  expect(router.state.location.pathname).toBe('/accounts/1')
})

it('says the transaction is not found when it is not visible to the user', async () => {
  fakeApi({ 'GET /api/v1/transactions/TX-9': problem(404, 'NOT_FOUND') })
  openSignedIn('/transactions/TX-9')
  expect(await screen.findByRole('alert')).toHaveTextContent('İşlem bulunamadı')
  expect(screen.getByRole('alert')).toHaveTextContent('Bu numarayla size açık bir işlem yok.')
})

const detailRow = (label: string) => screen.getByText(label, { selector: 'dt' }).nextElementSibling!

it('shows the sender and the recipient apart, marks own accounts and tells the direction', async () => {
  fakeApi({
    'GET /api/v1/customers/c-1/accounts': reply(200, [account('1'), account('2')]),
    'GET /api/v1/transactions/TX-5': reply(200, {
      ...transaction('TX-5', { type: 'Transfer' }),
      sourceAccount: { accountNumber: '100000000001' },
      destinationAccount: { accountNumber: '********9876', maskedName: 'B*** K***' },
    }),
    'GET /api/v1/transactions/TX-6': reply(200, {
      ...transaction('TX-6', { type: 'Transfer' }),
      sourceAccount: { accountNumber: '100000000001' },
      destinationAccount: { accountNumber: '100000000002' },
    }),
  })
  const { router } = openSignedIn('/transactions/TX-5')
  expect(await screen.findByText('Giden')).toBeInTheDocument()
  expect(detailRow('Gönderen hesap')).toHaveTextContent(/^100000000001Kendi hesabım$/)
  expect(detailRow('Alıcı hesap')).toHaveTextContent(/^\*{8}9876 · B\*\*\* K\*\*\*$/)

  await act(() => router.navigate('/transactions/TX-6'))
  expect(await screen.findByText('Kendi hesaplarım arası')).toBeInTheDocument()
  expect(detailRow('Alıcı hesap')).toHaveTextContent(/^100000000002Kendi hesabım$/)
})

it('still shows the transaction when the own accounts cannot be read', async () => {
  fakeApi({
    'GET /api/v1/customers/c-1/accounts': problem(503, 'TEMPORARILY_UNAVAILABLE'),
    'GET /api/v1/transactions/TX-5': reply(200, {
      ...transaction('TX-5'),
      destinationAccount: { accountNumber: '100000000001' },
    }),
  })
  openSignedIn('/transactions/TX-5')
  expect(await screen.findByText(/"Kendi hesabım" işareti gösterilemiyor/)).toBeInTheDocument()
  expect(detailRow('Alıcı hesap')).toHaveTextContent(/^100000000001$/)
  expect(screen.queryByText('Yön', { selector: 'dt' })).not.toBeInTheDocument()
})
