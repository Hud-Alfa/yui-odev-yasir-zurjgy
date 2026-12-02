import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { signIn, signOut } from '../../src/features/auth/session'
import { endSession, getSessionState } from '../../src/storage/session'
import { deferred, fakeApi, type Handler, networkError, problem, reply } from '../fakeApi'
import { account, customer, openSignedIn } from './signedIn'

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
  sessionStorage.clear()
})

const hash = 'a'.repeat(64)
const me = (pinStatus = 'Set', extra: Record<string, unknown> = {}) =>
  reply(200, {
    ...customer,
    pinStatus,
    transactionLimit: null,
    systemMaxTransactionLimit: '50000.00',
    effectiveTransactionLimit: '50000.00',
    ...extra,
  })
const authorization = (extra: Record<string, unknown> = {}) =>
  reply(201, {
    id: 'auth-1',
    type: 'Transfer',
    sourceAccount: '100000000001',
    destinationAccount: '200000000002',
    recipientMaskedName: 'B*** K***',
    amount: '1250.50',
    currency: 'TRY',
    detailsHash: hash,
    expiresAt: '2026-12-02T10:05:00Z',
    ...extra,
  })
const succeeded = (extra: Record<string, unknown> = {}) =>
  reply(201, {
    reference: 'TX-9',
    type: 'Transfer',
    status: 'Succeeded',
    amount: '1250.50',
    currency: 'TRY',
    createdAt: '2026-12-02T10:00:00Z',
    ...extra,
  })

const accounts = 'GET /api/v1/customers/c-1/accounts'
const prepareTransfer = 'POST /api/v1/transfers/authorizations'
const confirmPath = 'POST /api/v1/payment-authorizations/auth-1/confirm'

function api(routes: Record<string, Handler | Handler[]> = {}) {
  return fakeApi({
    [accounts]: reply(200, [account('1', '5000.00')]),
    'GET /api/v1/me': me(),
    [prepareTransfer]: authorization(),
    ...routes,
  })
}

const bodyOf = (fake: ReturnType<typeof fakeApi>, key: string) => {
  const call = fake.fetch.mock.calls.filter(([url, init]) => `${init.method} ${new URL(String(url)).pathname}` === key).at(-1)
  return JSON.parse(String(call![1].body))
}
const count = (fake: ReturnType<typeof fakeApi>, key: string) => fake.calls().filter((call) => call === key).length
const stored = () => sessionStorage.getItem('paysync.pending')

async function fillTransfer(user: ReturnType<typeof openSignedIn>['user'], amount = '1250,5') {
  await user.type(await screen.findByLabelText(/Alıcı hesap numarası/), '200000000002')
  await user.type(screen.getByLabelText(/Tutar/), amount)
  await user.type(screen.getByLabelText(/Açıklama/), 'Kira')
  await user.click(screen.getByRole('button', { name: 'Devam et' }))
}

async function toConfirm(path = '/payments/transfer') {
  const opened = openSignedIn(path)
  await fillTransfer(opened.user)
  await screen.findByRole('heading', { name: 'İşlemi onaylayın' })
  return opened
}

const pinBox = () => screen.getByLabelText(/İşlem PIN’i/, { selector: 'input' })

it('asks for a PIN first and enforces the PIN rules before sending', async () => {
  const fake = api({
    'GET /api/v1/me': [me('NotSet'), me('Set')],
    'POST /api/v1/me/pin/codes': reply(202),
    'POST /api/v1/me/pin': reply(204),
  })
  const { user } = openSignedIn('/payments/transfer')
  expect(await screen.findByRole('heading', { name: 'İşlem PIN’i kurun' })).toBeInTheDocument()
  await user.type(screen.getByLabelText('Parola'), 'correct horse battery')
  await user.click(screen.getByRole('button', { name: 'E-posta kodu iste' }))

  const pin = await screen.findByLabelText(/^Yeni PIN$/)
  expect(pin).toHaveAttribute('type', 'password')
  expect(pin).toHaveAttribute('inputmode', 'numeric')
  expect(pin).toHaveAttribute('autocomplete', 'off')
  await user.type(screen.getByLabelText('E-posta kodu'), '123456')
  for (const bad of ['123456', '111111']) {
    await user.clear(pin)
    await user.type(pin, bad)
    await user.click(screen.getByRole('button', { name: 'PIN’i kur' }))
    expect(pin).toHaveAccessibleDescription(/tekrar veya sıra olamaz/)
  }
  await user.clear(pin)
  await user.type(pin, '135790')
  await user.type(screen.getByLabelText(/Yeni PIN \(tekrar\)/), '135791')
  await user.click(screen.getByRole('button', { name: 'PIN’i kur' }))
  expect(screen.getByLabelText(/Yeni PIN \(tekrar\)/)).toHaveAccessibleDescription('İki PIN aynı değil')
  expect(count(fake, 'POST /api/v1/me/pin')).toBe(0)

  await user.clear(screen.getByLabelText(/Yeni PIN \(tekrar\)/))
  await user.type(screen.getByLabelText(/Yeni PIN \(tekrar\)/), '135790')
  await user.click(screen.getByRole('button', { name: 'PIN’i kur' }))
  expect(await screen.findByText(/PIN kuruldu/)).toBeInTheDocument()
  expect(await screen.findByLabelText(/Alıcı hesap numarası/)).toBeInTheDocument()
  expect(bodyOf(fake, 'POST /api/v1/me/pin')).toEqual({ password: 'correct horse battery', code: '123456', pin: '135790' })
  // PIN hiçbir depoya yazılmaz.
  expect(JSON.stringify({ ...localStorage, ...sessionStorage })).not.toMatch(/135790|token-a/)
})

it('prepares, shows the server summary next to the PIN and confirms a transfer', async () => {
  const fake = api({ [confirmPath]: succeeded() })
  const { user } = await toConfirm()
  const summary = screen.getByLabelText('İşlem özeti')
  expect(within(summary).getByText('B*** K***')).toBeInTheDocument()
  expect(within(summary).getByText('200000000002')).toBeInTheDocument()
  expect(bodyOf(fake, prepareTransfer)).toEqual({
    sourceAccountId: '1',
    destinationAccountNumber: '200000000002',
    amount: '1250.50',
    currency: 'TRY',
    description: 'Kira',
  })

  expect(pinBox()).toHaveAttribute('type', 'password')
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  expect(await screen.findByRole('heading', { name: 'İşlem tamamlandı' })).toBeInTheDocument()
  expect(screen.getByText('TX-9')).toBeInTheDocument()
  expect(bodyOf(fake, confirmPath)).toEqual({ pin: '135790', detailsHash: hash })
  expect(stored()).toBeNull()
  // Bakiye yeniden okunur.
  await waitFor(() => expect(count(fake, accounts)).toBe(2))
})

it('deposits with one Idempotency-Key and without a PIN', async () => {
  const fake = api({ 'POST /api/v1/accounts/1/deposits': succeeded({ type: 'Deposit', amount: '10.00' }) })
  const { user } = openSignedIn('/payments/deposit?account=1')
  await user.type(await screen.findByLabelText(/Tutar/), '10')
  await user.click(screen.getByRole('button', { name: 'Devam et' }))
  expect(screen.queryByLabelText(/İşlem PIN’i/)).not.toBeInTheDocument()
  await user.click(await screen.findByRole('button', { name: '₺10,00 yükle' }))
  await screen.findByRole('heading', { name: 'İşlem tamamlandı' })

  const [, init] = fake.fetch.mock.calls.find(([url]) => String(url).endsWith('/deposits'))!
  const key = (init.headers as Record<string, string>)['Idempotency-Key']
  expect(key).toMatch(/^[0-9a-f-]{36}$/)
  expect(JSON.parse(String(init.body))).toEqual({ amount: '10.00', currency: 'TRY' })
  expect(fake.calls()).not.toContain('GET /api/v1/me')
})

it('prepares a withdrawal without a recipient', async () => {
  const fake = api({
    'POST /api/v1/withdrawals/authorizations': authorization({ type: 'Withdrawal', destinationAccount: undefined, recipientMaskedName: undefined }),
  })
  const { user } = openSignedIn('/payments/withdrawal')
  await user.type(await screen.findByLabelText(/Tutar/), '1250,50')
  await user.click(screen.getByRole('button', { name: 'Devam et' }))
  expect(await screen.findByRole('button', { name: '₺1.250,50 çek' })).toBeInTheDocument()
  expect(bodyOf(fake, 'POST /api/v1/withdrawals/authorizations')).toEqual({ sourceAccountId: '1', amount: '1250.50', currency: 'TRY' })
})

it('keeps a very large amount exact', async () => {
  const fake = api({ [prepareTransfer]: authorization({ amount: '12345678901234567.89' }) })
  const { user } = openSignedIn('/payments/transfer')
  await fillTransfer(user, '12345678901234567,89')
  expect(await screen.findByRole('button', { name: '₺12.345.678.901.234.567,89 gönder' })).toBeInTheDocument()
  expect(bodyOf(fake, prepareTransfer).amount).toBe('12345678901234567.89')
})

it('shows the limit error on the amount field when preparing', async () => {
  api({ [prepareTransfer]: problem(400, 'VALIDATION_FAILED', { errors: { amount: ['x'] } }) })
  const { user } = openSignedIn('/payments/transfer')
  await fillTransfer(user)
  await waitFor(() => expect(screen.getByLabelText(/Tutar/)).toHaveAccessibleDescription(/limitinizi aşıyor/))
})

it('drops the record after PIN_INCORRECT and PIN_LOCKED and keeps the lock message above the PIN setup', async () => {
  api({
    'GET /api/v1/me': [me('Set'), me('Locked')],
    [confirmPath]: [problem(422, 'PIN_INCORRECT', { remainingAttempts: 2 }), problem(422, 'PIN_LOCKED')],
  })
  const { user } = await toConfirm()
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  await waitFor(() => expect(pinBox()).toHaveAccessibleDescription(/PIN hatalı. Kalan deneme: 2/))
  expect(pinBox()).toHaveValue('')
  // Normal onayda yanlış PIN kesin sonuçtur; kayıt "Sonuç belirsiz" göstermemeli.
  expect(stored()).toBeNull()

  await user.type(pinBox(), '135791')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  expect(await screen.findByRole('heading', { name: 'Yeni işlem PIN’i kurun' })).toBeInTheDocument()
  expect(screen.getByRole('alert')).toHaveTextContent(/PIN’iniz kilitlendi/)
  expect(stored()).toBeNull()
})

it('leaves no record after PIN_INCORRECT and editing the details', async () => {
  api({ [confirmPath]: problem(422, 'PIN_INCORRECT', { remainingAttempts: 2 }) })
  const { user } = await toConfirm()
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  await waitFor(() => expect(pinBox()).toHaveAccessibleDescription(/Kalan deneme: 2/))
  await user.click(screen.getByRole('button', { name: 'Bilgileri düzenle' }))
  expect(await screen.findByLabelText(/Alıcı hesap numarası/)).toBeInTheDocument()
  expect(stored()).toBeNull()

  cleanup()
  endSession(getSessionState().session!)
  openSignedIn('/payments/transfer')
  expect(await screen.findByLabelText(/Alıcı hesap numarası/)).toBeInTheDocument()
  expect(screen.queryByRole('heading', { name: 'Sonuç belirsiz' })).not.toBeInTheDocument()
})

it('keeps the record when the repeat of an unknown result gets PIN_INCORRECT', async () => {
  api({ [confirmPath]: [networkError, problem(422, 'PIN_INCORRECT', { remainingAttempts: 2 })] })
  const { user } = await toConfirm()
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  await screen.findByRole('heading', { name: 'Sonuç belirsiz' })
  await user.type(pinBox(), '135791')
  await user.click(screen.getByRole('button', { name: 'Sonucu yeniden sor' }))
  await waitFor(() => expect(pinBox()).toHaveAccessibleDescription(/Kalan deneme: 2/))
  expect(screen.getByRole('heading', { name: 'Sonuç belirsiz' })).toBeInTheDocument()
  expect(JSON.parse(stored()!)).toEqual({ userId: 'u-1', authorizationId: 'auth-1', detailsHash: hash })
})

it.each([
  ['AUTHORIZATION_EXPIRED', /Onay süresi doldu/],
  ['AUTHORIZATION_MISMATCH', /hazırlananla aynı değil/],
  ['PIN_NOT_SET', /PIN’iniz yok/],
])('drops the record and returns to the form after %s', async (code, text) => {
  api({ [confirmPath]: problem(422, code) })
  const { user } = await toConfirm()
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  expect(await screen.findByRole('alert')).toHaveTextContent(text)
  expect(stored()).toBeNull()
})

it('shows a recorded failure with its number, like insufficient funds', async () => {
  api({ [confirmPath]: problem(422, 'INSUFFICIENT_FUNDS', { transactionReference: 'TX-F' }) })
  const { user } = await toConfirm()
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  expect(await screen.findByRole('heading', { name: 'İşlem başarısız' })).toBeInTheDocument()
  expect(screen.getByRole('alert')).toHaveTextContent('Bakiye yetersiz')
  expect(screen.getByRole('link', { name: 'İşlem no TX-F' })).toHaveAttribute('href', '/transactions/TX-F')
  expect(stored()).toBeNull()
})

it('sends one confirmation for a double click', async () => {
  const late = deferred()
  const fake = api({ [confirmPath]: late.handler })
  const { user } = await toConfirm()
  await user.type(pinBox(), '135790')
  const button = screen.getByRole('button', { name: '₺1.250,50 gönder' })
  await user.dblClick(button)
  late.resolve(succeeded())
  await screen.findByRole('heading', { name: 'İşlem tamamlandı' })
  expect(count(fake, confirmPath)).toBe(1)
})

it('sends one deposit for a double click', async () => {
  const late = deferred()
  const fake = api({ 'POST /api/v1/accounts/1/deposits': late.handler })
  const { user } = openSignedIn('/payments/deposit')
  await user.type(await screen.findByLabelText(/Tutar/), '10')
  await user.click(screen.getByRole('button', { name: 'Devam et' }))
  await user.dblClick(await screen.findByRole('button', { name: '₺10,00 yükle' }))
  late.resolve(succeeded({ type: 'Deposit', amount: '10.00' }))
  await screen.findByRole('heading', { name: 'İşlem tamamlandı' })
  expect(count(fake, 'POST /api/v1/accounts/1/deposits')).toBe(1)
})

it.each([
  ['a network error', networkError],
  ['503', problem(503, 'TEMPORARILY_UNAVAILABLE')],
  ['409', problem(409, 'TRANSACTION_IN_PROGRESS', { transactionReference: 'TX-9' })],
  ['500', problem(500, 'INTERNAL_ERROR')],
  ['429', problem(429, 'RATE_LIMITED')],
])('calls the result unknown after %s and asks again with the same authorization', async (_, failure) => {
  const fake = api({ [confirmPath]: [failure, succeeded()] })
  const { user } = await toConfirm()
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  expect(await screen.findByRole('heading', { name: 'Sonuç belirsiz' })).toBeInTheDocument()
  expect(screen.queryByRole('heading', { name: 'İşlem başarısız' })).not.toBeInTheDocument()
  // Önce bakiye: hesaplar yeniden okunur ve bağlantı olarak gösterilir.
  expect(await screen.findByRole('link', { name: /100000000001/ })).toBeInTheDocument()
  expect(JSON.parse(stored()!)).toEqual({ userId: 'u-1', authorizationId: 'auth-1', detailsHash: hash })

  // Sayfa yeniden açılınca kayıttan devam edilir; PIN yeniden istenir.
  cleanup()
  endSession(getSessionState().session!)
  const again = openSignedIn('/payments/transfer')
  expect(await screen.findByRole('heading', { name: 'Sonuç belirsiz' })).toBeInTheDocument()
  expect(pinBox()).toHaveValue('')
  await again.user.type(pinBox(), '135790')
  await again.user.click(screen.getByRole('button', { name: 'Sonucu yeniden sor' }))
  expect(await screen.findByRole('heading', { name: 'İşlem tamamlandı' })).toBeInTheDocument()
  expect(count(fake, confirmPath)).toBe(2)
  expect(count(fake, prepareTransfer)).toBe(1)
  expect(stored()).toBeNull()
})

it('keeps the record after 401 and asks again after signing in', async () => {
  const fake = api({ [confirmPath]: [problem(401, 'UNAUTHORIZED'), succeeded()] })
  const { user } = await toConfirm()
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: '₺1.250,50 gönder' }))
  await waitFor(() => expect(getSessionState().session).toBeNull())
  expect(JSON.parse(stored()!)).toEqual({ userId: 'u-1', authorizationId: 'auth-1', detailsHash: hash })

  cleanup()
  const again = openSignedIn('/payments/transfer')
  expect(await screen.findByRole('heading', { name: 'Sonuç belirsiz' })).toBeInTheDocument()
  await again.user.type(pinBox(), '135790')
  await again.user.click(screen.getByRole('button', { name: 'Sonucu yeniden sor' }))
  expect(await screen.findByRole('heading', { name: 'İşlem tamamlandı' })).toBeInTheDocument()
  expect(count(fake, confirmPath)).toBe(2)
  expect(stored()).toBeNull()
})

it('repeats an unknown deposit with the same key and body', async () => {
  const fake = api({
    'POST /api/v1/accounts/1/deposits': [problem(503, 'TEMPORARILY_UNAVAILABLE'), succeeded({ type: 'Deposit' })],
  })
  const { user } = openSignedIn('/payments/deposit')
  await user.type(await screen.findByLabelText(/Tutar/), '99,99')
  await user.click(screen.getByRole('button', { name: 'Devam et' }))
  await user.click(await screen.findByRole('button', { name: '₺99,99 yükle' }))
  await screen.findByRole('heading', { name: 'Sonuç belirsiz' })
  const record = JSON.parse(stored()!)
  expect(Object.keys(record).sort()).toEqual(['accountId', 'body', 'key', 'userId'])

  await user.click(screen.getByRole('button', { name: 'Sonucu yeniden sor' }))
  await screen.findByRole('heading', { name: 'İşlem tamamlandı' })
  const sent = fake.fetch.mock.calls.filter(([url]) => String(url).endsWith('/deposits'))
  expect(sent).toHaveLength(2)
  for (const [, init] of sent) {
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBe(record.key)
    expect(JSON.parse(String(init.body))).toEqual({ amount: '99.99', currency: 'TRY' })
  }
})

it('removes the record when another user signs in or the user signs out', async () => {
  const record = JSON.stringify({ userId: 'u-1', authorizationId: 'auth-1', detailsHash: hash })
  fakeApi({
    'POST /api/v1/auth/login': reply(200, { accessToken: 'token-b', expiresAt: '2026-12-02T11:00:00Z' }),
    'GET /api/v1/me': [reply(200, customer), reply(200, { ...customer, userId: 'u-2' })],
    'POST /api/v1/auth/logout': reply(204),
  })
  sessionStorage.setItem('paysync.pending', record)
  await signIn('ada@paysync.example', 'correct horse battery')
  expect(stored()).toBe(record)
  await signIn('b@paysync.example', 'correct horse battery')
  expect(stored()).toBeNull()

  sessionStorage.setItem('paysync.pending', JSON.stringify({ userId: 'u-2', authorizationId: 'auth-1', detailsHash: hash }))
  await signOut()
  expect(stored()).toBeNull()
})

it('offers the payment links on the account and the home page', async () => {
  fakeApi({
    'GET /api/v1/accounts/1': reply(200, account('1', '10.00')),
    'GET /api/v1/accounts/1/transactions': reply(200, { items: [] }),
  })
  openSignedIn('/accounts/1')
  const links = await screen.findByRole('list', { name: 'Hızlı işlemler' })
  expect(within(links).getByRole('link', { name: 'Para gönder' })).toHaveAttribute('href', '/payments/transfer?account=1')
  expect(within(links).getByRole('link', { name: 'Para yükle' })).toHaveAttribute('href', '/payments/deposit?account=1')
  expect(within(links).getByRole('link', { name: 'Para çek' })).toHaveAttribute('href', '/payments/withdrawal?account=1')
})

it('shows the personal, system and effective limit in settings', async () => {
  api({
    'GET /api/v1/me': me('Locked', {
      transactionLimit: '1000.00',
      effectiveTransactionLimit: '1000.00',
    }),
  })
  openSignedIn('/settings')
  const limits = await screen.findByRole('region', { name: 'İşlem limiti' })
  expect(limits).toHaveTextContent('Kişisel limit₺1.000,00')
  expect(limits).toHaveTextContent('Sistem sınırı₺50.000,00')
  expect(limits).toHaveTextContent('Geçerli limit₺1.000,00')
  expect(screen.getByRole('region', { name: 'İşlem PIN’i' })).toHaveTextContent('Kilitli')
})

it('says when no personal limit is set', async () => {
  api()
  openSignedIn('/settings')
  expect(await screen.findByRole('region', { name: 'İşlem limiti' })).toHaveTextContent('Kişisel limitTanımlı değil')
})

it('changes the personal limit with the PIN and shows the new values', async () => {
  const fake = api({
    'GET /api/v1/me': [me(), me('Set', { transactionLimit: '750.00', effectiveTransactionLimit: '750.00' })],
    'PUT /api/v1/me/transaction-limit': [
      problem(422, 'PIN_INCORRECT', { remainingAttempts: 4 }),
      reply(200, { transactionLimit: '750.00', systemMaxTransactionLimit: '50000.00', effectiveTransactionLimit: '750.00' }),
    ],
  })
  const { user } = openSignedIn('/settings')
  const amount = await screen.findByLabelText(/Yeni limit/)
  await user.type(amount, '0')
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: 'Limiti kaydet' }))
  expect(amount).toHaveAccessibleDescription(/0’dan büyük/)
  expect(count(fake, 'PUT /api/v1/me/transaction-limit')).toBe(0)

  await user.clear(amount)
  await user.type(amount, '750')
  await user.click(screen.getByRole('button', { name: 'Limiti kaydet' }))
  await waitFor(() => expect(pinBox()).toHaveAccessibleDescription(/Kalan deneme: 4/))
  expect(pinBox()).toHaveValue('')

  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: 'Limiti kaydet' }))
  expect(await screen.findByText('Kişisel limit kaydedildi.')).toBeInTheDocument()
  await waitFor(() => expect(screen.getByRole('region', { name: 'İşlem limiti' })).toHaveTextContent('Kişisel limit₺750,00'))
  expect(bodyOf(fake, 'PUT /api/v1/me/transaction-limit')).toEqual({ amount: '750.00', pin: '135790' })
})

it('does not call an unknown limit change a failure and reads the values again', async () => {
  const fake = api({ 'PUT /api/v1/me/transaction-limit': problem(503, 'TEMPORARILY_UNAVAILABLE') })
  const { user } = openSignedIn('/settings')
  await user.type(await screen.findByLabelText(/Yeni limit/), '750')
  await user.type(pinBox(), '135790')
  await user.click(screen.getByRole('button', { name: 'Limiti kaydet' }))
  expect(await screen.findByText(/değişip değişmediği anlaşılamadı/)).toBeInTheDocument()
  await waitFor(() => expect(count(fake, 'GET /api/v1/me')).toBe(2))
  expect(count(fake, 'PUT /api/v1/me/transaction-limit')).toBe(1)
})

it('lets a customer with a PIN set it again from settings', async () => {
  api()
  const { user } = openSignedIn('/settings')
  await user.click(await screen.findByRole('button', { name: 'PIN’i unuttum, yeniden kur' }))
  expect(screen.getByRole('heading', { name: 'İşlem PIN’i kurun' })).toBeInTheDocument()
})

it('offers the other own accounts as recipients, marks them and never the sender', async () => {
  const fake = api({ [accounts]: reply(200, [account('1', '5000.00'), account('2'), account('3', '0.00', 'Passive')]) })
  const { user } = openSignedIn('/payments/transfer')
  const recipients = await screen.findByRole('group', { name: 'Alıcı' })
  const own = within(recipients).getAllByRole('radio')
  // Gönderen (1) ve pasif hesap (3) listede yok; yalnızca 2 ve "Başka hesap".
  expect(own.map((radio) => radio.closest('label')!.textContent)).toEqual(['100000000002Kendi hesabım', 'Başka hesap'])
  expect(within(recipients).getByRole('radio', { name: 'Başka hesap' })).toBeChecked()

  await user.click(within(recipients).getByRole('radio', { name: /100000000002/ }))
  expect(screen.queryByLabelText(/Alıcı hesap numarası/)).not.toBeInTheDocument()
  await user.type(screen.getByLabelText(/Tutar/), '10')
  await user.click(screen.getByRole('button', { name: 'Devam et' }))
  await screen.findByRole('heading', { name: 'İşlemi onaylayın' })
  expect(bodyOf(fake, prepareTransfer)).toMatchObject({ sourceAccountId: '1', destinationAccountNumber: '100000000002' })
})

it('drops the own recipient when it becomes the sender', async () => {
  api({ [accounts]: reply(200, [account('1', '5000.00'), account('2', '10.00')]) })
  const { user } = openSignedIn('/payments/transfer')
  const recipients = await screen.findByRole('group', { name: 'Alıcı' })
  await user.click(within(recipients).getByRole('radio', { name: /100000000002/ }))
  await user.selectOptions(screen.getByLabelText('Gönderen hesap'), '100000000002 · ₺10,00')
  const now = screen.getByRole('group', { name: 'Alıcı' })
  expect(within(now).getAllByRole('radio').map((radio) => radio.closest('label')!.textContent)).toEqual([
    '100000000001Kendi hesabım',
    'Başka hesap',
  ])
  expect(within(now).getAllByRole('radio').some((radio) => (radio as HTMLInputElement).checked)).toBe(false)
})
