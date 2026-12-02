import { act, fireEvent, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, useMatch, useNavigate } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { expect, it, vi } from 'vitest'
import { AuthScreen } from '../../src/features/auth/AuthScreen/AuthScreen'
import type { FormFailure, LoginValues, RegisterValues } from '../../src/features/auth/authValues'

const onLogin = vi.fn<(values: LoginValues) => Promise<FormFailure<LoginValues> | undefined>>()
const onRegister = vi.fn<(values: RegisterValues) => Promise<FormFailure<RegisterValues> | undefined>>()

function Page() {
  const navigate = useNavigate()
  return (
    <AuthScreen
      mode={useMatch('/register') ? 'register' : 'login'}
      onModeChange={(mode) => navigate(`/${mode}`)}
      onLogin={onLogin}
      onRegister={onRegister}
    />
  )
}

function open(...paths: string[]) {
  onLogin.mockReset().mockResolvedValue({ message: 'Giriş yapılamadı' })
  onRegister.mockReset().mockResolvedValue(undefined)
  const router = createMemoryRouter(
    [
      {
        element: <Page />,
        children: [
          { path: '/login', element: null },
          { path: '/register', element: null },
        ],
      },
    ],
    { initialEntries: paths },
  )
  render(<RouterProvider router={router} />)
  return { router, user: userEvent.setup() }
}

const titles = { login: 'Giriş yap', register: 'Kayıt ol' }
const pane = (mode: keyof typeof titles) => screen.getByRole('region', { name: titles[mode] })
const loginEmail = () => within(pane('login')).getByLabelText('E-posta')
const loginPassword = () => within(pane('login')).getByLabelText('Parola')
const newPassword = () => within(pane('register')).getByLabelText('Parola')
const button = (mode: keyof typeof titles, name: string) =>
  within(pane(mode)).getByRole('button', { name })
// Rol sorguları inert'i dikkate almaz; geçiş düğmesi formların dışındaki tek düğmedir.
const switchButton = (name: string) =>
  screen.getAllByRole('button', { name }).find((found) => !found.closest('section'))!

it.each([
  ['/login', 'login', 'register'],
  ['/register', 'register', 'login'],
] as const)('opens the form of %s and makes the other one inert', (path, shown, hidden) => {
  open(path)
  expect(pane(shown)).not.toHaveAttribute('inert')
  expect(pane(hidden)).toHaveAttribute('inert')
  expect(document.body).toHaveFocus()
  expect(loginPassword()).toHaveAttribute('autocomplete', 'current-password')
  expect(newPassword()).toHaveAttribute('autocomplete', 'new-password')
})

it('does not send the hidden form', async () => {
  const { router, user } = open('/login')
  await user.type(loginEmail(), 'ada@paysync.example')
  await act(() => router.navigate('/register'))
  fireEvent.change(loginPassword(), { target: { value: 'gizli-parola' } })
  fireEvent.submit(loginPassword())
  expect(onLogin).not.toHaveBeenCalled()
})

it('changes the form with the button, back and forward, and moves focus to its title', async () => {
  const { router, user } = open('/login')
  await user.click(switchButton('Kayıt ol'))
  expect(router.state.location.pathname).toBe('/register')
  expect(pane('login')).toHaveAttribute('inert')
  expect(within(pane('register')).getByRole('heading')).toHaveFocus()

  await act(() => router.navigate(-1))
  expect(pane('register')).toHaveAttribute('inert')
  expect(within(pane('login')).getByRole('heading')).toHaveFocus()

  await act(() => router.navigate(1))
  expect(pane('login')).toHaveAttribute('inert')
})

it('clears passwords, their visibility and old errors on a change, but keeps the email', async () => {
  const { router, user } = open('/login')
  await user.type(loginEmail(), 'ada@paysync.example')
  await user.type(loginPassword(), 'gizli-parola')
  await user.click(button('login', 'Parolayı göster'))
  await user.click(button('login', 'Giriş yap'))
  expect(await screen.findByRole('alert')).toHaveTextContent('Giriş yapılamadı')

  await user.click(switchButton('Kayıt ol'))
  await user.type(newPassword(), 'baska-parola')
  await act(() => router.navigate(-1))

  expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  expect(loginEmail()).toHaveValue('ada@paysync.example')
  expect(loginPassword()).toHaveValue('')
  expect(loginPassword()).toHaveAttribute('type', 'password')
  expect(newPassword()).toHaveValue('')
})

it('clears the password after a failed sign-in and keeps the email and the error', async () => {
  const { user } = open('/login')
  await user.type(loginEmail(), 'ada@paysync.example')
  await user.type(loginPassword(), 'gizli-parola{Enter}')

  expect(await screen.findByRole('alert')).toHaveTextContent('Giriş yapılamadı')
  expect(loginEmail()).toHaveValue('ada@paysync.example')
  expect(loginPassword()).toHaveValue('')
  expect(loginPassword()).toHaveFocus()
})

it('ends in the last chosen form after fast clicks, without waiting for an animation', async () => {
  const { router, user } = open('/login')
  for (let click = 0; click < 5; click++) {
    await user.click(switchButton(click % 2 ? 'Giriş yap' : 'Kayıt ol'))
  }
  expect(router.state.location.pathname).toBe('/register')
  expect(pane('register')).not.toHaveAttribute('inert')
  expect(pane('login')).toHaveAttribute('inert')
})

it('sends once and blocks the button and back while sending', async () => {
  const { router, user } = open('/register', '/login')
  let finish: (failure: FormFailure<LoginValues>) => void = () => {}
  onLogin.mockReturnValue(new Promise((resolve) => (finish = resolve)))

  await user.type(loginEmail(), 'ada@paysync.example')
  await user.type(loginPassword(), 'gizli-parola{Enter}{Enter}')
  expect(onLogin).toHaveBeenCalledExactlyOnceWith({
    email: 'ada@paysync.example',
    password: 'gizli-parola',
  })
  expect(screen.getByRole('button', { name: 'Giriş yapılıyor' })).toHaveAttribute('aria-disabled', 'true')
  expect(switchButton('Kayıt ol')).toBeDisabled()

  await act(() => router.navigate(-1))
  expect(router.state.location.pathname).toBe('/login')
  expect(pane('register')).toHaveAttribute('inert')

  await act(async () => finish({ fields: { email: 'Adresi kontrol edin' } }))
  expect(loginEmail()).toHaveAccessibleDescription('Adresi kontrol edin')
  expect(loginEmail()).toHaveFocus()

  await act(() => router.navigate(-1))
  expect(pane('login')).toHaveAttribute('inert')
})

it('checks the registration before sending it, and clears the password after success', async () => {
  const { user } = open('/register')
  const field = (name: string) => screen.getByLabelText(name)
  await user.type(field('Ad'), 'Ada')
  await user.type(field('Soyad'), 'Yılmaz')
  await user.type(within(pane('register')).getByLabelText('E-posta'), 'ada@paysync.example')
  await user.type(newPassword(), 'aaaaaaaaaaaa')
  await user.type(field('Telefon (isteğe bağlı)'), '0555{Enter}')

  expect(onRegister).not.toHaveBeenCalled()
  expect(newPassword()).toHaveAccessibleDescription(/en az 5 farklı karakter olmalı/)
  expect(newPassword()).toHaveFocus()
  expect(field('Telefon (isteğe bağlı)')).toBeInvalid()

  await user.clear(newPassword())
  await user.type(newPassword(), 'uzun-bir-parola')
  expect(newPassword()).toBeValid()
  expect(newPassword()).toHaveFocus()
  await user.clear(field('Telefon (isteğe bağlı)'))
  await user.click(screen.getByRole('button', { name: 'Kaydı oluştur' }))

  expect(onRegister).toHaveBeenCalledExactlyOnceWith({
    firstName: 'Ada',
    lastName: 'Yılmaz',
    email: 'ada@paysync.example',
    password: 'uzun-bir-parola',
    phone: '',
  })
  expect(newPassword()).toHaveValue('')
})
