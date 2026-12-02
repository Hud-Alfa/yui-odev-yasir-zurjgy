import { afterEach, expect, it, vi } from 'vitest'
import { getMe, login, logout, resendEmailCode, verifyEmail } from '../../src/api/auth'
import { listAccounts, openAccount } from '../../src/api/accounts'
import { parseApiUrl, request } from '../../src/api/client'
import { errorMessage } from '../../src/features/errorMessage'
import {
  activateSession,
  createSession,
  endSession,
  getSessionState,
  setNotice,
} from '../../src/storage/session'
import { deferred, fakeApi, networkError, problem, reply } from '../fakeApi'

const customer = { userId: 'u-1', email: 'ada@paysync.example', role: 'Customer', customerId: 'c-1', customerStatus: 'Active' } as const

function signedIn(token = 'token-a') {
  const session = createSession(token)
  activateSession(session, customer)
  return session
}

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
  setNotice(null)
})

it.each([
  ['http://localhost:8080', 'http://localhost:8080'],
  ['https://api.example.test/', 'https://api.example.test'],
  ['', null],
  ['localhost:8080', null],
  ['ftp://api.example.test', null],
  ['http://user:pass@api.example.test', null],
  ['http://api.example.test/api', null],
  ['http://api.example.test/?x=1', null],
])('accepts only a plain origin as VITE_API_URL: "%s"', (value, expected) => {
  expect(parseApiUrl(value)).toBe(expected)
})

it('adds the token only to protected requests on the API origin', async () => {
  const { fetch } = fakeApi({
    'POST /api/v1/auth/login': reply(200, { accessToken: 'token-a', expiresAt: '2026-12-02T10:00:00Z' }),
    'GET /api/v1/me': reply(200, customer),
  })

  expect(await login('ada@paysync.example', 'gizli-parola-123')).toEqual({ ok: true, data: 'token-a' })
  expect(await getMe(signedIn())).toEqual({ ok: true, data: customer })

  const [[loginUrl, loginInit], [meUrl, meInit]] = fetch.mock.calls
  expect(String(loginUrl)).toBe('http://localhost:8080/api/v1/auth/login')
  expect(loginInit.headers).not.toHaveProperty('Authorization')
  expect(String(meUrl)).toBe('http://localhost:8080/api/v1/me')
  expect(meInit.headers).toHaveProperty('Authorization', 'Bearer token-a')
  for (const init of [loginInit, meInit]) {
    expect(init).toMatchObject({ credentials: 'omit', cache: 'no-store', redirect: 'error' })
  }
})

it('keeps the path segment of a customer id inside the API', async () => {
  const { calls } = fakeApi({})
  await listAccounts(signedIn(), '../../evil')
  expect(calls()).toEqual(['GET /api/v1/customers/..%2F..%2Fevil/accounts'])
})

it('reads code, traceId and field names from problem+json, never the title', async () => {
  fakeApi({ 'POST /api/v1/auth/email-verification': problem(400, 'VALIDATION_FAILED', { errors: { code: ['bad'] } }) })
  const result = await verifyEmail('ada@paysync.example', '12345')
  expect(result).toEqual({
    ok: false,
    error: { kind: 'http', status: 400, code: 'VALIDATION_FAILED', traceId: 'trace-1', fields: ['code'], retryAfter: undefined },
  })
  expect(!result.ok && errorMessage(result.error)).not.toContain('Server title')
})

it('shows a general message with the traceId for an unknown code', async () => {
  fakeApi({ 'GET /api/v1/me': problem(418, 'SOMETHING_NEW') })
  const result = await getMe(signedIn())
  expect(!result.ok && errorMessage(result.error)).toBe(
    'Beklenmeyen bir hata oluştu. Tekrar deneyin. Destek kodu: trace-1',
  )
})

it.each([
  ['broken JSON', () => new Response('{"code":', { status: 500, headers: { 'Content-Type': 'application/problem+json' } })],
  ['an HTML page', () => new Response('<h1>Bad gateway</h1>', { status: 502, headers: { 'Content-Type': 'text/html' } })],
  ['an empty body', () => new Response(null, { status: 503 })],
])('survives an error with %s', async (_, handler) => {
  fakeApi({ 'POST /api/v1/auth/login': handler })
  const result = await login('ada@paysync.example', 'gizli-parola-123')
  expect(result).toMatchObject({ ok: false, error: { kind: 'http', code: undefined } })
  expect(!result.ok && errorMessage(result.error)).toBe('Beklenmeyen bir hata oluştu. Tekrar deneyin.')
})

it('treats a success that is not JSON as an invalid response', async () => {
  fakeApi({ 'POST /api/v1/auth/login': () => new Response('<html>', { status: 200, headers: { 'Content-Type': 'text/html' } }) })
  expect(await login('ada@paysync.example', 'gizli-parola-123')).toEqual({ ok: false, error: { kind: 'invalid' } })
})

it('accepts 202 and 204 without a body', async () => {
  fakeApi({
    'POST /api/v1/auth/email-verification/resend': reply(202),
    'POST /api/v1/auth/email-verification': reply(204),
  })
  expect(await resendEmailCode('ada@paysync.example')).toEqual({ ok: true, data: undefined })
  expect(await verifyEmail('ada@paysync.example', '123456')).toEqual({ ok: true, data: undefined })
})

it('does not send the same request again before Retry-After has passed', async () => {
  const { fetch } = fakeApi({
    'POST /api/v1/limited': [reply(429, { code: 'RATE_LIMITED' }, { 'Retry-After': '30' }), reply(204)],
  })
  const first = await request('POST', '/api/v1/limited')
  expect(first).toMatchObject({ ok: false, error: { status: 429, retryAfter: 30 } })
  expect(!first.ok && errorMessage(first.error)).toBe('Çok fazla deneme yapıldı. 30 saniye sonra tekrar deneyin.')

  expect(await request('POST', '/api/v1/limited')).toMatchObject({ ok: false, error: { status: 429 } })
  expect(fetch).toHaveBeenCalledTimes(1)

  const now = Date.now()
  vi.spyOn(Date, 'now').mockReturnValue(now + 31_000)
  expect(await request('POST', '/api/v1/limited')).toEqual({ ok: true, data: undefined })
  expect(fetch).toHaveBeenCalledTimes(2)
})

it('survives a 429 without a body or Retry-After', async () => {
  fakeApi({ 'POST /api/v1/auth/email-verification/resend': reply(429) })
  const result = await resendEmailCode('ada@paysync.example')
  expect(!result.ok && errorMessage(result.error)).toBe('Çok fazla deneme yapıldı. Biraz bekleyip tekrar deneyin.')
})

it('reports a network error once and does not repeat a POST', async () => {
  const { fetch } = fakeApi({ 'POST /api/v1/customers/c-1/accounts': networkError })
  const result = await openAccount(signedIn(), 'c-1')
  expect(result).toEqual({ ok: false, error: { kind: 'network' } })
  expect(fetch).toHaveBeenCalledTimes(1)
})

it('closes the session whose protected request got 401', async () => {
  fakeApi({ 'GET /api/v1/me': reply(401) })
  const session = signedIn()
  await getMe(session)
  expect(session.signal.aborted).toBe(true)
  expect(getSessionState()).toMatchObject({ session: null, user: null, notice: 'expired' })
})

it('keeps the session when the sign-in request gets 401', async () => {
  fakeApi({ 'POST /api/v1/auth/login': problem(401, 'INVALID_CREDENTIALS') })
  const session = signedIn()
  const result = await login('ada@paysync.example', 'yanlis-parola-123')
  expect(!result.ok && errorMessage(result.error)).toBe('E-posta veya parola hatalı.')
  expect(getSessionState().session).toBe(session)
})

it('ignores a late 401 and a late answer of an old session', async () => {
  const late401 = deferred()
  const lateList = deferred()
  fakeApi({
    'GET /api/v1/me': late401.handler,
    'GET /api/v1/customers/c-1/accounts': lateList.handler,
  })
  const old = signedIn('token-old')
  const pendingMe = getMe(old)
  const pendingList = listAccounts(old, 'c-1')
  const current = signedIn('token-new')

  late401.resolve(reply(401))
  lateList.resolve(reply(200, [{ id: 'a', accountNumber: '1', currency: 'TRY', balance: '5.00', status: 'Active' }]))

  expect(await pendingMe).toEqual({ ok: false, error: { kind: 'aborted' } })
  expect(await pendingList).toEqual({ ok: false, error: { kind: 'aborted' } })
  expect(getSessionState().session).toBe(current)
})

it('sends logout with the old token after the local session has ended', async () => {
  const { fetch } = fakeApi({ 'POST /api/v1/auth/logout': reply(204) })
  const session = signedIn('token-a')
  endSession(session)
  expect(await logout(session.token)).toEqual({ ok: true, data: undefined })
  expect(fetch.mock.calls[0][1].headers).toHaveProperty('Authorization', 'Bearer token-a')
})

it('keeps amounts as strings without losing digits', async () => {
  const balances = ['0.00', '1250.50', '99999999999999999.99']
  fakeApi({
    'GET /api/v1/customers/c-1/accounts': () =>
      new Response(
        `[${balances.map((balance, index) => `{"id":"${index}","accountNumber":"1","currency":"TRY","balance":"${balance}","status":"Active","createdAt":"2026-12-01T10:00:00Z"}`).join(',')}]`,
        { status: 200, headers: { 'Content-Type': 'application/json' } },
      ),
  })
  const result = await listAccounts(signedIn(), 'c-1')
  expect(result.ok && result.data.map((account) => account.balance)).toEqual(balances)
})
