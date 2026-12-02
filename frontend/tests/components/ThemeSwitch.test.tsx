import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ThemeSwitch } from '../../src/components/ThemeSwitch/ThemeSwitch'
import { startTheme } from '../../src/storage/theme'
import { system } from '../systemTheme'

const key = 'paysync.theme'
const root = document.documentElement
let stop = () => {}

function renderSwitch() {
  stop = startTheme()
  render(<ThemeSwitch />)
  return screen.getByRole('switch', { name: 'Açık tema' })
}

function closeStorage() {
  const closed = () => {
    throw new DOMException('closed', 'SecurityError')
  }
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(closed)
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(closed)
}

afterEach(() => stop())

describe('ThemeSwitch', () => {
  it('changes and stores the theme with the keyboard', async () => {
    const user = userEvent.setup()
    const themeSwitch = renderSwitch()
    expect(themeSwitch).toBeChecked()

    await user.tab()
    expect(themeSwitch).toHaveFocus()
    await user.keyboard(' ')
    expect(themeSwitch).not.toBeChecked()
    expect(root).toHaveAttribute('data-theme', 'dark')
    expect({ ...localStorage }).toEqual({ [key]: 'dark' })

    await user.keyboard('{Enter}')
    expect(themeSwitch).toBeChecked()
    expect({ ...localStorage }).toEqual({ [key]: 'light' })
  })

  it('follows the system until the user chooses', async () => {
    const themeSwitch = renderSwitch()
    act(() => system.setDark(true))
    expect(themeSwitch).not.toBeChecked()
    expect(localStorage).toHaveLength(0)

    await userEvent.click(themeSwitch)
    act(() => system.setDark(false))
    act(() => system.setDark(true))
    expect(themeSwitch).toBeChecked()
  })

  it('ignores an invalid stored value', () => {
    localStorage.setItem(key, 'blue')
    system.setDark(true)
    expect(renderSwitch()).not.toBeChecked()
  })

  it('still works when storage is closed', async () => {
    closeStorage()
    const themeSwitch = renderSwitch()
    await userEvent.click(themeSwitch)
    expect(themeSwitch).not.toBeChecked()
    act(() => system.setDark(false))
    expect(themeSwitch).not.toBeChecked()
  })

  it('keeps the last choice when pressed quickly, then ends the color fade', async () => {
    const themeSwitch = renderSwitch()
    for (let i = 0; i < 3; i++) fireEvent.click(themeSwitch)

    expect(themeSwitch).not.toBeChecked()
    expect(root).toHaveAttribute('data-theme', 'dark')
    expect({ ...localStorage }).toEqual({ [key]: 'dark' })
    expect(root).toHaveAttribute('data-theme-changing')
    await waitFor(() => expect(root).not.toHaveAttribute('data-theme-changing'))
  })

  it('changes at once when reduced motion is on', () => {
    system.setReducedMotion(true)
    const themeSwitch = renderSwitch()
    fireEvent.click(themeSwitch)
    expect(root).toHaveAttribute('data-theme', 'dark')
    expect(root).not.toHaveAttribute('data-theme-changing')
  })
})

// Ön script kuralı tekrarlar; ikisi ayrışırsa açılışta yanlış tema görünür.
describe('theme.js', () => {
  it.each([
    { stored: 'light', systemDark: true, expected: 'light' },
    { stored: 'dark', systemDark: false, expected: 'dark' },
    { stored: 'blue', systemDark: true, expected: 'dark' },
    { stored: null, systemDark: false, expected: 'light' },
    { stored: 'closed', systemDark: true, expected: 'dark' },
  ])('agrees with the app: $stored, system dark $systemDark', async ({ stored, systemDark, expected }) => {
    if (stored === 'closed') closeStorage()
    else if (stored) localStorage.setItem(key, stored)
    system.setDark(systemDark)

    delete root.dataset.theme
    vi.resetModules()
    const script = '../../public/theme.js'
    await import(/* @vite-ignore */ script)
    expect(root).toHaveAttribute('data-theme', expected)

    stop = startTheme()
    expect(root).toHaveAttribute('data-theme', expected)
  })
})
