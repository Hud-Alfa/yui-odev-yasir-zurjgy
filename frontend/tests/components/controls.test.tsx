import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, it, vi } from 'vitest'
import { Button } from '../../src/components/Button/Button'
import { PasswordField } from '../../src/components/PasswordField/PasswordField'
import { TextField } from '../../src/components/TextField/TextField'

it('does not react to a click or Enter while pending, and keeps focus', async () => {
  const user = userEvent.setup()
  const onClick = vi.fn()
  const onSubmit = vi.fn((event: { preventDefault: () => void }) => event.preventDefault())
  const form = (pending: boolean) => (
    <form onSubmit={onSubmit}>
      <input aria-label="Alan" />
      <Button type="submit" pendingLabel={pending && 'Gönderiliyor'} onClick={onClick}>
        Gönder
      </Button>
    </form>
  )
  const { rerender } = render(form(false))
  await user.click(screen.getByRole('button', { name: 'Gönder' }))
  expect(onSubmit).toHaveBeenCalledTimes(1)

  rerender(form(true))
  const button = screen.getByRole('button', { name: 'Gönderiliyor' })
  expect(button).toHaveFocus()
  expect(button).toHaveAttribute('aria-disabled', 'true')
  await user.click(button)
  await user.type(screen.getByRole('textbox'), '{Enter}')
  expect(onSubmit).toHaveBeenCalledTimes(1)
  expect(onClick).toHaveBeenCalledTimes(1)
})

it('connects the label, hint and error to the field', () => {
  render(<TextField label="E-posta" hint="Açıklama" error="Hatalı adres" />)
  const field = screen.getByRole('textbox', { name: 'E-posta' })
  expect(field).toBeInvalid()
  expect(field).toHaveAccessibleDescription('Açıklama Hatalı adres')
})

it('shows and hides the password', async () => {
  const user = userEvent.setup()
  render(<PasswordField label="Parola" autoComplete="current-password" />)
  const field = screen.getByLabelText('Parola')
  expect(field).toHaveAttribute('type', 'password')

  await user.click(screen.getByRole('button', { name: 'Parolayı göster' }))
  expect(field).toHaveAttribute('type', 'text')
  await user.click(screen.getByRole('button', { name: 'Parolayı gizle' }))
  expect(field).toHaveAttribute('type', 'password')
})
