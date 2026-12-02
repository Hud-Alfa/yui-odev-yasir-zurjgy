import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { afterEach, expect, it } from 'vitest'
import { routes } from '../../src/app/routes'
import { endSession, getSessionState, setNotice } from '../../src/storage/session'
import { deferred, fakeApi, type Handler, networkError, problem, reply } from '../fakeApi'

const email = 'ada@paysync.example'
const password = 'gizli-parola-123'
const customer = { userId: 'u-1', email, role: 'Customer', customerId: 'c-1', customerStatus: 'Active' }
const account = (id: string, balance = '0.00') => ({
  id,
  accountNumber: `10000000000${id}`,
  currency: 'TRY',
  balance,
  status: 'Active',
  createdAt: '2026-12-01T10:00:00Z',
})
const signIn: Record<string, Handler> = {
  'POST /api/v1/auth/login': reply(200, { accessToken: 'token-a', expiresAt: '2026-12-02T10:00:00Z' }),
  'GET /api/v1/me': reply(200, customer),
}

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
  setNotice(null)
})

function open(path: string) {
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  render(<RouterProvider router={router} />)
  return { router, user: userEvent.setup() }
}

const loginPane = () => screen.getByRole('region', { name: 'Giriş yap' })

async function logIn(user: ReturnType<typeof userEvent.setup>) {
  await user.type(within(loginPane()).getByLabelText('E-posta'), email)
  await user.type(within(loginPane()).getByLabelText('Parola'), password)
  await user.click(within(loginPane()).getByRole('button', { name: 'Giriş yap' }))
}

it('registers, verifies the email and then says that approval is pending', async () => {
  const api = fakeApi({
    'POST /api/v1/customers': reply(201, { customerId: 'c-1', customerNumber: '100001', status: 'PendingApproval' }),
    'POST /api/v1/auth/email-verification': [problem(422, 'VERIFICATION_CODE_INVALID'), reply(204)],
  })
  const { router, user } = open('/register')
  const pane = screen.getByRole('region', { name: 'Kayıt ol' })
  await user.type(within(pane).getByLabelText('Ad'), 'Ada')
  await user.type(within(pane).getByLabelText('Soyad'), 'Lovelace')
  await user.type(within(pane).getByLabelText('E-posta'), email)
  await user.type(within(pane).getByLabelText('Parola'), password)
  await user.click(within(pane).getByRole('button', { name: 'Kaydı oluştur' }))

  expect(await screen.findByRole('heading', { name: 'E-posta doğrulama' })).toBeInTheDocument()
  expect(router.state.location.pathname).toBe('/verify-email')
  expect(router.state.location.search).toBe('')
  // Boş telefon gönderilmez.
  expect(JSON.parse(api.fetch.mock.calls[0][1].body as string)).toEqual({
    email,
    password,
    firstName: 'Ada',
    lastName: 'Lovelace',
  })
  expect(screen.getByLabelText('E-posta')).toHaveValue(email)

  await user.type(screen.getByLabelText('Doğrulama kodu'), '111111')
  await user.click(screen.getByRole('button', { name: 'Doğrula' }))
  expect(await screen.findByText('Kod geçersiz veya süresi dolmuş. Yeni kod isteyebilirsiniz.')).toBeInTheDocument()
  expect(screen.getByLabelText('Doğrulama kodu')).toHaveAttribute('aria-invalid', 'true')
  expect(screen.getByLabelText('Doğrulama kodu')).toHaveValue('')
  expect(screen.getByLabelText('Doğrulama kodu')).toHaveFocus()
  expect(screen.getByLabelText('E-posta')).toHaveValue(email)

  await user.clear(screen.getByLabelText('Doğrulama kodu'))
  await user.type(screen.getByLabelText('Doğrulama kodu'), '123456')
  await user.click(screen.getByRole('button', { name: 'Doğrula' }))
  expect(await screen.findByRole('heading', { name: 'Yönetici onayı bekleniyor' })).toBeInTheDocument()
})

it('asks for the email again when the code screen opens without one', async () => {
  const api = fakeApi({ 'POST /api/v1/auth/email-verification/resend': reply(202) })
  const { user } = open('/verify-email')
  expect(screen.getByLabelText('E-posta')).toHaveValue('')

  await user.click(screen.getByRole('button', { name: 'Yeni kod gönder' }))
  expect(screen.getByText('Yeni kod için geçerli bir e-posta adresi yazın.')).toBeInTheDocument()
  expect(api.fetch).not.toHaveBeenCalled()

  await user.type(screen.getByLabelText('E-posta'), email)
  await user.click(screen.getByRole('button', { name: 'Yeni kod gönder' }))
  // Cevap, adresin kayıtlı olup olmadığını söylemez.
  expect(await screen.findByText(/Adres kayıtlı ve henüz doğrulanmamışsa/)).toBeInTheDocument()
})

it('opens the code screen for an unverified email', async () => {
  fakeApi({ 'POST /api/v1/auth/login': problem(403, 'EMAIL_NOT_VERIFIED') })
  const { router, user } = open('/login')
  await logIn(user)
  expect(await screen.findByText('E-posta adresiniz henüz doğrulanmadı.')).toBeInTheDocument()
  expect(router.state.location.pathname).toBe('/verify-email')
  expect(screen.getByLabelText('E-posta')).toHaveValue(email)
})

it.each([
  ['CUSTOMER_PENDING_APPROVAL', 'Kaydınız yönetici onayı bekliyor. Onaylandığında giriş yapabilirsiniz.'],
  ['CUSTOMER_REJECTED', 'Kaydınız yönetici tarafından onaylanmadı. Bu hesapla giriş yapılamaz.'],
])('explains %s at sign-in without opening a session', async (code, message) => {
  fakeApi({ 'POST /api/v1/auth/login': problem(403, code) })
  const { user } = open('/login')
  await logIn(user)
  expect(await within(loginPane()).findByRole('alert')).toHaveTextContent(message)
  expect(getSessionState().session).toBeNull()
})

it('shows the accounts of the customer in API order after sign-in', async () => {
  const api = fakeApi({
    ...signIn,
    'GET /api/v1/customers/c-1/accounts': reply(200, [account('2', '1250.50'), account('1')]),
  })
  const { router, user } = open('/login')
  await logIn(user)

  const cards = await screen.findAllByRole('article')
  expect(router.state.location.pathname).toBe('/accounts')
  expect(cards.map((card) => card.getAttribute('aria-label'))).toEqual([
    'TRY hesabı, Hesap no 100000000002',
    'TRY hesabı, Hesap no 100000000001',
  ])
  expect(within(cards[0]).getByText('₺1.250,50')).toBeInTheDocument()
  // Ad profilden; grafik ve son işlemler bütün hesapların işlemlerinden (K55) okunur.
  expect(api.calls()).toEqual([
    'POST /api/v1/auth/login',
    'GET /api/v1/me',
    'GET /api/v1/customers/c-1',
    'GET /api/v1/customers/c-1/accounts',
    'GET /api/v1/accounts/2/transactions',
    'GET /api/v1/accounts/1/transactions',
  ])

  // Gizli bakiye DOM'da ve ekran okuyucu metninde yoktur.
  await user.click(screen.getByRole('button', { name: 'Bakiyeleri gizle' }))
  expect(document.body).not.toHaveTextContent('1.250,50')
})

it('sends an admin to the pending customers list', async () => {
  const api = fakeApi({
    ...signIn,
    'GET /api/v1/me': reply(200, { userId: 'u-2', email, role: 'Admin' }),
    'GET /api/v1/customers': reply(200, { items: [], page: 1, pageSize: 100, hasNext: false }),
  })
  const { router, user } = open('/login')
  await logIn(user)
  expect(await screen.findByRole('heading', { name: 'Onay bekleyen müşteri yok' })).toBeInTheDocument()
  expect(router.state.location.pathname).toBe('/admin')
  expect(screen.getByRole('button', { name: 'Çıkış yap' })).toBeInTheDocument()
  expect(api.calls()).toEqual(['POST /api/v1/auth/login', 'GET /api/v1/me', 'GET /api/v1/customers'])
})

it('sends a protected address to sign-in and says that a reload needs a new sign-in', async () => {
  const { router } = open('/accounts')
  await waitFor(() => expect(router.state.location.pathname).toBe('/login'))
  expect(await screen.findByText(/Sayfa yenilendiyse güvenlik için yeniden giriş yapın/)).toBeInTheDocument()
})

it('keeps only the newest list when an older request answers late', async () => {
  const late = deferred()
  fakeApi({
    ...signIn,
    'GET /api/v1/customers/c-1/accounts': [
      problem(503, 'TEMPORARILY_UNAVAILABLE'),
      late.handler,
      reply(200, [account('1'), account('2')]),
    ],
  })
  const { user } = open('/login')
  await logIn(user)
  const retry = await screen.findByRole('button', { name: 'Tekrar dene' })

  // İki tıklama aynı render içinde işlenir; böylece iki istek üst üste biner.
  act(() => {
    retry.click()
    retry.click()
  })
  await waitFor(() => expect(screen.getAllByRole('article')).toHaveLength(2))
  await act(async () => late.resolve(reply(200, [account('1')])))
  expect(screen.getAllByRole('article')).toHaveLength(2)
})

it('shows loading, then an error with retry, then the empty list', async () => {
  const list = deferred()
  fakeApi({ ...signIn, 'GET /api/v1/customers/c-1/accounts': [list.handler, reply(200, [])] })
  const { user } = open('/login')
  await logIn(user)

  expect(await screen.findByRole('status', { name: '' })).toHaveTextContent('Hesaplar yükleniyor')
  await act(async () => list.resolve(problem(503, 'TEMPORARILY_UNAVAILABLE')))
  expect(await screen.findByRole('alert')).toHaveTextContent('Hizmet geçici olarak kullanılamıyor')

  await user.click(screen.getByRole('button', { name: 'Tekrar dene' }))
  expect(await screen.findByRole('heading', { name: 'Henüz hesabınız yok' })).toBeInTheDocument()
})

async function startOpening(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: 'Yeni hesap aç' }))
  return screen.getByRole('button', { name: 'Hesabı aç' })
}

it('opens an account once on a double click and refreshes the list', async () => {
  const created = deferred()
  const api = fakeApi({
    ...signIn,
    'GET /api/v1/customers/c-1/accounts': [reply(200, [account('1')]), reply(200, [account('1'), account('2')])],
    'POST /api/v1/customers/c-1/accounts': created.handler,
  })
  const { user } = open('/login')
  await logIn(user)
  const confirm = await startOpening(user)

  await user.dblClick(confirm)
  await act(async () => created.resolve(reply(201, account('2'))))

  await waitFor(() => expect(screen.getAllByRole('article')).toHaveLength(2))
  expect(api.calls().filter((call) => call.startsWith('POST /api/v1/customers'))).toHaveLength(1)
  const post = api.fetch.mock.calls.find(([url, init]) => init.method === 'POST' && String(url).endsWith('/customers/c-1/accounts'))!
  expect(JSON.parse(post[1].body as string)).toEqual({ currency: 'TRY' })
})

it.each([
  ['ACCOUNT_LIMIT_REACHED', 'Açabileceğiniz hesap sayısının sınırına ulaştınız.'],
  ['CUSTOMER_NOT_ACTIVE', 'Müşteri kaydınız aktif değil; yeni hesap açılamaz.'],
])('explains %s without refreshing or repeating', async (code, message) => {
  const api = fakeApi({
    ...signIn,
    'GET /api/v1/customers/c-1/accounts': reply(200, [account('1')]),
    'POST /api/v1/customers/c-1/accounts': problem(422, code),
  })
  const { user } = open('/login')
  await logIn(user)
  await user.click(await startOpening(user))
  expect(await screen.findByRole('alert')).toHaveTextContent(message)
  expect(api.calls().filter((call) => call.endsWith('/accounts'))).toHaveLength(2)
})

it('refreshes the list first when the result of opening is unknown', async () => {
  const api = fakeApi({
    ...signIn,
    'GET /api/v1/customers/c-1/accounts': [reply(200, [account('1')]), reply(200, [account('1'), account('2')])],
    'POST /api/v1/customers/c-1/accounts': networkError,
  })
  const { user } = open('/login')
  await logIn(user)
  await user.click(await startOpening(user))

  expect(await screen.findByRole('alert')).toHaveTextContent('Hesabın açılıp açılmadığı anlaşılamadı')
  expect(screen.getAllByRole('article')).toHaveLength(2)
  // Ana sayfanın işlem istekleri sayılmaz; sıra hesap açma ve liste yenilemedir.
  const accountCalls = api.calls().filter((call) => !call.endsWith('/transactions'))
  expect(accountCalls.slice(-2)).toEqual(['POST /api/v1/customers/c-1/accounts', 'GET /api/v1/customers/c-1/accounts'])
  // Kullanıcı karar verene kadar yeniden gönderilmez.
  expect(screen.getByRole('button', { name: 'Hesabı aç' })).toBeInTheDocument()
})

it('signs out locally at once and says so when the server does not answer', async () => {
  const api = fakeApi({
    ...signIn,
    'GET /api/v1/customers/c-1/accounts': reply(200, [account('1', '1250.50')]),
    'POST /api/v1/auth/logout': networkError,
  })
  const { router, user } = open('/login')
  await logIn(user)
  await screen.findAllByRole('article')

  await user.click(screen.getByRole('button', { name: 'Çıkış yap' }))
  await waitFor(() => expect(router.state.location.pathname).toBe('/login'))
  expect(getSessionState().session).toBeNull()
  expect(document.body).not.toHaveTextContent('1.250,50')
  expect(await screen.findByText(/sunucudaki oturum süresi dolana kadar açık kalabilir/)).toBeInTheDocument()
  expect(api.fetch.mock.calls.at(-1)![1].headers).toHaveProperty('Authorization', 'Bearer token-a')
})

it('does not show the accounts of the previous user after a new sign-in', async () => {
  const oldList = deferred()
  fakeApi({
    'POST /api/v1/auth/login': [
      reply(200, { accessToken: 'token-a', expiresAt: '2026-12-02T10:00:00Z' }),
      reply(200, { accessToken: 'token-b', expiresAt: '2026-12-02T10:00:00Z' }),
    ],
    'GET /api/v1/me': [reply(200, customer), reply(200, { ...customer, email: 'b@paysync.example', customerId: 'c-2' })],
    'GET /api/v1/customers/c-1/accounts': oldList.handler,
    'GET /api/v1/customers/c-2/accounts': reply(200, []),
    'POST /api/v1/auth/logout': reply(204),
  })
  const { user } = open('/login')
  await logIn(user)
  await user.click(await screen.findByRole('button', { name: 'Çıkış yap' }))
  await logIn(user)
  expect(await screen.findByRole('heading', { name: 'Henüz hesabınız yok' })).toBeInTheDocument()

  await act(async () => oldList.resolve(reply(200, [account('1', '777.00')])))
  expect(screen.queryAllByRole('article')).toHaveLength(0)
  expect(document.body).not.toHaveTextContent('777,00')
})

it('keeps nothing but the theme and sidebar choice in browser storage', async () => {
  fakeApi({ ...signIn, 'GET /api/v1/customers/c-1/accounts': reply(200, [account('1')]) })
  const { user } = open('/login')
  await user.click(screen.getByRole('switch'))
  await logIn(user)
  await screen.findAllByRole('article')
  await user.click(screen.getByRole('button', { name: 'Kenar çubuğu' }))
  expect(Object.keys(localStorage).sort()).toEqual(['paysync.sidebar', 'paysync.theme'])
  expect(sessionStorage).toHaveLength(0)
  expect(document.cookie).toBe('')
})
