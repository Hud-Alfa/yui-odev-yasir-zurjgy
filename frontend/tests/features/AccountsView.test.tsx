import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, it, vi } from 'vitest'
import type { NewAccountTileProps } from '../../src/components/NewAccountTile/NewAccountTile'
import {
  type AccountSummary,
  AccountsView,
} from '../../src/features/accounts/AccountsView/AccountsView'

const statuses = ['Active', 'Passive', 'Closed'] as const
const balances = ['1250.50', '99999999999999999.99', '0.00']

const accounts = (count: number): AccountSummary[] =>
  Array.from({ length: count }, (_, index) => ({
    id: `id-${index}`,
    accountNumber: `10000000000${index}`,
    currency: 'TRY',
    balance: balances[index % 3],
    status: statuses[index % 3],
  }))

const tile = (props?: Partial<NewAccountTileProps>): NewAccountTileProps => ({
  step: 'idle',
  onStart: vi.fn(),
  onCancel: vi.fn(),
  onConfirm: vi.fn(),
  ...props,
})

it.each([0, 1, 3, 5])('shows %i accounts and the new account tile', (count) => {
  render(<AccountsView state={{ kind: 'ready', accounts: accounts(count) }} newAccount={tile()} />)
  expect(screen.queryAllByRole('article')).toHaveLength(count)
  expect(screen.getByRole('button', { name: 'Yeni hesap aç' })).toBeInTheDocument()
  expect(screen.queryAllByRole('heading', { name: 'Henüz hesabınız yok' })).toHaveLength(count ? 0 : 1)
})

it('shows the number, full balance and status on each card', () => {
  render(<AccountsView state={{ kind: 'ready', accounts: accounts(3) }} />)
  const expected = [
    ['100000000000', '₺1.250,50', 'Aktif'],
    ['100000000001', '₺99.999.999.999.999.999,99', 'Pasif'],
    ['100000000002', '₺0,00', 'Kapalı'],
  ]
  expected.forEach(([number, balance, status]) => {
    const card = screen.getByRole('article', { name: new RegExp(`TRY hesabı.*${number}`) })
    expect(card).toHaveTextContent(number)
    expect(card).toHaveTextContent(balance)
    expect(within(card).getByText(status)).toBeInTheDocument()
  })
})

it('removes every hidden balance from the DOM', async () => {
  const user = userEvent.setup()
  const { container } = render(<AccountsView state={{ kind: 'ready', accounts: accounts(3) }} />)

  await user.click(screen.getByRole('button', { name: 'Bakiyeleri gizle' }))
  expect(screen.getAllByText('Bakiye gizli')).toHaveLength(3)
  expect(container.innerHTML).not.toMatch(/1\.?250|99\.?999|0[.,]00/)
  expect(localStorage).toHaveLength(0)

  await user.click(screen.getByRole('button', { name: 'Bakiyeleri göster' }))
  expect(container).toHaveTextContent('₺1.250,50')
})

it('announces loading, and offers a retry after an error', async () => {
  const { rerender } = render(<AccountsView state={{ kind: 'loading' }} />)
  expect(screen.getByRole('status')).toHaveTextContent('Hesaplar yükleniyor')

  const onRetry = vi.fn()
  rerender(<AccountsView state={{ kind: 'error', message: 'Bağlantı yok', onRetry }} />)
  expect(screen.getByRole('alert')).toHaveTextContent('Bağlantı yok')
  await userEvent.click(screen.getByRole('button', { name: 'Tekrar dene' }))
  expect(onRetry).toHaveBeenCalledOnce()
})

// compact: onay şeridin altına taşınır, odak yine onay ve geri dönüşte başlatma düğmesindedir.
it.each([false, true])('confirms a new account once and keeps focus in the tile (compact: %s)', async (compact) => {
  const user = userEvent.setup()
  const props = tile()
  const view = (changed: Partial<NewAccountTileProps>) => (
    <AccountsView compact={compact} state={{ kind: 'ready', accounts: [] }} newAccount={{ ...props, ...changed }} />
  )
  const { rerender } = render(view({}))
  await user.click(screen.getByRole('button', { name: 'Yeni hesap aç' }))
  expect(props.onStart).toHaveBeenCalledOnce()

  rerender(view({ step: 'confirm', error: 'Hesap sınırına ulaştınız' }))
  expect(screen.getByRole('alert')).toHaveTextContent('Hesap sınırına ulaştınız')
  expect(screen.getByRole('button', { name: 'Hesabı aç' })).toHaveFocus()
  // Sıkışık görünümde şeritte değil: kayan liste onayla uzamaz.
  expect(screen.queryByRole('list', { name: 'Hesaplar' })?.contains(screen.getByRole('alert')) ?? false).toBe(!compact)

  rerender(view({ step: 'pending' }))
  await user.click(screen.getByRole('button', { name: 'Hesap açılıyor' }))
  expect(props.onConfirm).not.toHaveBeenCalled()
  expect(screen.getByRole('button', { name: 'Vazgeç' })).toBeDisabled()

  rerender(view({ step: 'idle' }))
  expect(screen.getByRole('button', { name: 'Yeni hesap aç' })).toHaveFocus()
})
