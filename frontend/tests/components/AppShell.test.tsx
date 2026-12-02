import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router'
import { expect, it, vi } from 'vitest'
import { AppShell } from '../../src/components/AppShell/AppShell'

const key = 'paysync.sidebar'
const allowedKeys = ['paysync.sidebar', 'paysync.theme']
const roleName = 'Müşteri'

function renderShell() {
  return render(
    <MemoryRouter initialEntries={['/accounts']}>
      <AppShell
        navGroups={[
          {
            label: 'Genel',
            items: [
              { to: '/accounts', label: 'Ana sayfa', icon: 'home', end: true },
              { to: '/reports', label: 'Raporlar', icon: 'chart' },
            ],
          },
        ]}
        email="ada@paysync.example"
        role={roleName}
        onSignOut={() => {}}
      >
        <h1>İçerik</h1>
      </AppShell>
    </MemoryRouter>,
  )
}

const toggle = () => screen.getByRole('button', { name: 'Kenar çubuğu' })

it('collapses and expands the sidebar with the keyboard and remembers the choice', async () => {
  const user = userEvent.setup()
  const { unmount } = renderShell()
  const button = toggle()
  expect(button).toHaveAttribute('aria-expanded', 'true')
  expect(document.getElementById(button.getAttribute('aria-controls')!)).toBe(
    screen.getByRole('navigation', { name: 'Ana menü' }),
  )

  await user.tab()
  await user.tab()
  expect(button).toHaveFocus()
  await user.keyboard('{Enter}')
  expect(button).toHaveAttribute('aria-expanded', 'false')
  expect(localStorage.getItem(key)).toBe('collapsed')

  // Daraltılmışken yalnızca ikon görünür; bağlantıların adı yine okunur.
  expect(screen.getByRole('link', { name: 'Ana sayfa' })).toHaveAttribute('aria-current', 'page')
  expect(screen.getByRole('link', { name: 'Raporlar' })).toHaveAttribute('href', '/reports')
  expect(screen.getByRole('button', { name: 'Çıkış yap' })).toBeInTheDocument()
  // Daraltılınca yazı söner, simge kalır; erişilebilir ad tek parça "PaySync" olarak kalır.
  const banner = screen.getByRole('banner')
  const logo = within(banner).getByRole('img', { name: 'PaySync' })
  expect(logo.querySelector('img')).toHaveAttribute('alt', '')
  expect(banner).toHaveTextContent('PaySync')
  expect(within(banner).getByText('Kenar çubuğu')).toBeInTheDocument()

  unmount()
  renderShell()
  expect(toggle()).toHaveAttribute('aria-expanded', 'false')
  toggle().focus()
  await user.keyboard(' ')
  expect(toggle()).toHaveAttribute('aria-expanded', 'true')
  expect(localStorage.getItem(key)).toBe('expanded')
  expect(Object.keys(localStorage).every((name) => allowedKeys.includes(name))).toBe(true)
})

it('falls back to the expanded sidebar for a broken stored value', () => {
  localStorage.setItem(key, '{"collapsed":true}')
  renderShell()
  expect(toggle()).toHaveAttribute('aria-expanded', 'true')
})

it('still toggles when storage is closed', async () => {
  const closed = () => {
    throw new DOMException('closed', 'SecurityError')
  }
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(closed)
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(closed)
  renderShell()
  await userEvent.setup().click(toggle())
  expect(toggle()).toHaveAttribute('aria-expanded', 'false')
})
