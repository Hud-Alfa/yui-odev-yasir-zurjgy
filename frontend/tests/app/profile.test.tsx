import { screen, within } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import { endSession, getSessionState } from '../../src/storage/session'
import { deferred, fakeApi, type Handler, problem, reply } from '../fakeApi'
import { openSignedIn } from './signedIn'

const profile = (version: number, extra: Record<string, unknown> = {}) => ({
  id: 'c-1',
  customerNumber: '1000000001',
  email: 'ada@paysync.example',
  firstName: 'Ada',
  lastName: 'Lovelace',
  phone: '+905551112233',
  status: 'Active',
  createdAt: '2026-12-01T10:00:00Z',
  version,
  ...extra,
})

const me = reply(200, {
  userId: 'u-1',
  email: 'ada@paysync.example',
  role: 'Customer',
  customerId: 'c-1',
  customerStatus: 'Active',
})

afterEach(() => {
  const { session } = getSessionState()
  if (session) endSession(session)
})

function openProfile(routes: Record<string, Handler | Handler[]>) {
  const api = fakeApi({ 'GET /api/v1/me': me, ...routes })
  return { api, ...openSignedIn('/settings') }
}

const section = () => screen.findByRole('region', { name: 'Profil' })

it('saves the own name and phone with the read version and an empty phone as null', async () => {
  const { api, user } = openProfile({
    'GET /api/v1/customers/c-1': reply(200, profile(3)),
    'PUT /api/v1/customers/c-1': reply(200, profile(4, { firstName: 'Augusta', phone: null })),
  })
  const panel = await section()
  const firstName = await within(panel).findByRole('textbox', { name: 'Ad' })
  expect(firstName).toHaveValue('Ada')
  await user.clear(firstName)
  await user.type(firstName, ' Augusta ')
  await user.clear(within(panel).getByRole('textbox', { name: /Telefon/ }))
  await user.click(within(panel).getByRole('button', { name: 'Profili kaydet' }))

  expect(await within(panel).findByText('Profil kaydedildi.')).toBeInTheDocument()
  expect(within(panel).getByRole('textbox', { name: 'Ad' })).toHaveValue('Augusta')
  const call = api.fetch.mock.calls.find(([, init]) => init.method === 'PUT')!
  expect(new URL(String(call[0])).pathname).toBe('/api/v1/customers/c-1')
  expect(JSON.parse(String(call[1].body))).toEqual({ firstName: 'Augusta', lastName: 'Lovelace', phone: null, version: 3 })
})

it('checks the fields before sending', async () => {
  const { api, user } = openProfile({ 'GET /api/v1/customers/c-1': reply(200, profile(1)) })
  const panel = await section()
  const lastName = await within(panel).findByRole('textbox', { name: 'Soyad' })
  await user.clear(lastName)
  const phone = within(panel).getByRole('textbox', { name: /Telefon/ })
  await user.clear(phone)
  await user.type(phone, '0555')
  await user.click(within(panel).getByRole('button', { name: 'Profili kaydet' }))
  expect(lastName).toHaveAccessibleDescription(/Soyadınızı yazın/)
  expect(phone).toHaveAccessibleDescription(/ülke koduyla/)
  expect(api.calls()).not.toContain('PUT /api/v1/customers/c-1')
})

it('reloads the profile when it changed elsewhere', async () => {
  const { user } = openProfile({
    'GET /api/v1/customers/c-1': [reply(200, profile(1)), reply(200, profile(2, { firstName: 'Augusta' }))],
    'PUT /api/v1/customers/c-1': problem(409, 'CONCURRENCY_CONFLICT'),
  })
  const panel = await section()
  await within(panel).findByRole('textbox', { name: 'Ad' })
  await user.click(within(panel).getByRole('button', { name: 'Profili kaydet' }))
  expect(await within(panel).findByText(/başka bir yerde değişti/)).toBeInTheDocument()
  expect(within(panel).getByRole('textbox', { name: 'Ad' })).toHaveValue('Augusta')
})

it('shows loading, then a load error with retry', async () => {
  const slow = deferred()
  const { user } = openProfile({ 'GET /api/v1/customers/c-1': [slow.handler, reply(200, profile(1))] })
  const panel = await section()
  expect(within(panel).getByText('Profil yükleniyor')).toBeInTheDocument()
  slow.resolve(problem(503, 'TEMPORARILY_UNAVAILABLE'))
  expect(await within(panel).findByText('Profil yüklenemedi')).toBeInTheDocument()
  await user.click(within(panel).getByRole('button', { name: 'Tekrar dene' }))
  expect(await within(panel).findByRole('textbox', { name: 'Ad' })).toHaveValue('Ada')
})
