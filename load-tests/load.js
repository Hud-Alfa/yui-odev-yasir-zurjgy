// k6 yük senaryosu: setup() örnek kullanıcıları API ve Mailpit üzerinden gerçek akışla açar;
// iki senaryo ardışık koşar. Ortam değişkenleri run.ps1'den gelir.
import http from 'k6/http'
import { Counter, Trend } from 'k6/metrics'
import { fail, sleep } from 'k6'

const API = __ENV.API_URL || 'http://api:8080'
const MAILPIT = __ENV.MAILPIT_URL || 'http://mailpit:8025'
const USERS = Number(__ENV.USERS || 40)
const SECONDS = Number(__ENV.SECONDS || 90)
const ADMIN_EMAIL = __ENV.ADMIN_EMAIL
const ADMIN_PASSWORD = __ENV.ADMIN_PASSWORD
const USER_PASSWORD = __ENV.USER_PASSWORD
const PIN = '482915'
let failureLogs = 0 // VU başına
const JSON_HEADERS = { 'Content-Type': 'application/json' }

const transferMs = { scattered: new Trend('transfer_ms_scattered', true), hot: new Trend('transfer_ms_hot', true) }
const transferOk = { scattered: new Counter('transfer_ok_scattered'), hot: new Counter('transfer_ok_hot') }
const transferFailed = { scattered: new Counter('transfer_failed_scattered'), hot: new Counter('transfer_failed_hot') }

export const options = {
  setupTimeout: '15m',
  scenarios: {
    scattered: { executor: 'constant-vus', exec: 'scattered', vus: USERS, duration: `${SECONDS}s`, startTime: '0s' },
    hot: { executor: 'constant-vus', exec: 'hot', vus: USERS, duration: `${SECONDS}s`, startTime: `${SECONDS + 15}s` },
  },
  summaryTrendStats: ['med', 'p(95)', 'p(99)', 'max'],
  // Eşik yalnızca alt metriklerin özette görünmesi için; her zaman geçer.
  thresholds: {
    'http_req_duration{name:authorize}': ['max>=0'],
    'http_req_duration{name:confirm}': ['max>=0'],
  },
}

function post(path, body, token, headers = {}, name = path) {
  const h = { ...JSON_HEADERS, ...headers }
  if (token) h.Authorization = `Bearer ${token}`
  // name etiketi, kimlikli yolların ayrı metrik üretmesini önler.
  return http.post(`${API}${path}`, body === null ? null : JSON.stringify(body), { headers: h, tags: { name } })
}

// E-posta kuyruktan gider; kod gelene kadar bekler.
function mailCode(email, subject) {
  for (let i = 0; i < 60; i++) {
    const query = encodeURIComponent(`to:"${email}" subject:"${subject}"`)
    const found = http.get(`${MAILPIT}/api/v1/search?query=${query}`, { headers: { Host: 'localhost' } })
    const messages = found.status === 200 ? found.json('messages') : []
    if (messages && messages.length > 0) {
      const text = http.get(`${MAILPIT}/api/v1/message/${messages[0].ID}`, { headers: { Host: 'localhost' } }).json('Text')
      const match = /: (\d{6})\b/.exec(text)
      if (match) return match[1]
    }
    sleep(0.5)
  }
  return fail(`no ${subject} email for ${email}`)
}

function errorCode(res) {
  try {
    return res.json('code')
  } catch {
    return '-'
  }
}

function expect(res, status, what) {
  if (res.status !== status) fail(`${what}: expected ${status}, got ${res.status} ${res.body}`)
  return res
}

function login(email, password) {
  return expect(post('/api/v1/auth/login', { email, password }), 200, 'login').json('accessToken')
}

function createUser(name, adminToken) {
  const email = `${name}@load.example.test`
  const registered = expect(post('/api/v1/customers', {
    email, password: USER_PASSWORD, firstName: 'Load', lastName: name,
  }), 201, 'register').json()
  expect(post('/api/v1/auth/email-verification', { email, code: mailCode(email, 'verify your email') }), 204, 'verify email')
  expect(post(`/api/v1/customers/${registered.customerId}/approve`, null, adminToken), 200, 'approve')
  const token = login(email, USER_PASSWORD)
  const account = expect(post(`/api/v1/customers/${registered.customerId}/accounts`, { currency: 'TRY' }, token), 201, 'open account').json()
  expect(post('/api/v1/me/pin/codes', { password: USER_PASSWORD }, token), 202, 'pin code')
  expect(post('/api/v1/me/pin', { password: USER_PASSWORD, code: mailCode(email, 'set your PIN'), pin: PIN }, token), 204, 'set pin')
  expect(post(`/api/v1/accounts/${account.id}/deposits`, { amount: '10000.00', currency: 'TRY' }, token,
    { 'Idempotency-Key': `seed-${name}` }), 201, 'deposit')
  return { token, accountId: account.id, accountNumber: account.accountNumber }
}

export function setup() {
  if (USERS < 2) fail('USERS must be at least 2')
  if (!ADMIN_EMAIL || !ADMIN_PASSWORD || !USER_PASSWORD) fail('ADMIN_EMAIL, ADMIN_PASSWORD and USER_PASSWORD are required')
  const adminToken = login(ADMIN_EMAIL, ADMIN_PASSWORD)
  const run = Date.now().toString(36)
  const users = []
  for (let i = 0; i < USERS; i++) users.push(createUser(`u${run}x${i}`, adminToken))
  return { users, hot: createUser(`hot${run}`, adminToken) }
}

function transfer(kind, source, destinationNumber) {
  const start = Date.now()
  let ok = false
  const auth = post('/api/v1/transfers/authorizations', {
    sourceAccountId: source.accountId, destinationAccountNumber: destinationNumber, amount: '1.00', currency: 'TRY',
  }, source.token, {}, 'authorize')
  let last = auth
  if (auth.status === 201) {
    const { id, detailsHash } = auth.json()
    last = post(`/api/v1/payment-authorizations/${id}/confirm`, { pin: PIN, detailsHash }, source.token, {}, 'confirm')
    ok = last.status === 201
  }
  transferMs[kind].add(Date.now() - start)
  ;(ok ? transferOk : transferFailed)[kind].add(1)
  // Hata dağılımı raporda gerekir; gövde yalnızca hata kodunu içerir, kullanıcı verisi yok.
  if (!ok && failureLogs++ < 5) console.error(`${kind} failed: ${last.status} ${errorCode(last)}`)
}

export function scattered(data) {
  const index = (__VU - 1) % data.users.length
  const other = (index + 1 + Math.floor(Math.random() * (data.users.length - 1))) % data.users.length
  transfer('scattered', data.users[index], data.users[other].accountNumber)
}

export function hot(data) {
  transfer('hot', data.users[(__VU - 1) % data.users.length], data.hot.accountNumber)
}
