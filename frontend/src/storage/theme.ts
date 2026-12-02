import { useSyncExternalStore } from 'react'

export type Theme = 'light' | 'dark'

const storageKey = 'paysync.theme'
const listeners = new Set<() => void>()
// Depolama kapalıysa seçim sayfa açık kaldıkça burada yaşar.
let choice: Theme | null = null
let fadeTimer: ReturnType<typeof setTimeout> | undefined

function readChoice(): Theme | null {
  try {
    const value = localStorage.getItem(storageKey)
    return value === 'light' || value === 'dark' ? value : null
  } catch {
    return null
  }
}

function apply(theme: Theme) {
  document.documentElement.dataset.theme = theme
  document.documentElement.style.colorScheme = theme
  listeners.forEach((listener) => listener())
}

/**
 * Renkler global.css'teki kısa geçişle değişir. View Transition kullanılmadı: Edge 158'de
 * geçiş sürerken tıklamalar kayboluyordu. Art arda basışta geçiş yarıda yön değiştirir.
 */
function change(theme: Theme) {
  if (theme === getTheme()) return
  const root = document.documentElement
  // Gizli sekmede geçiş ilerlemez; sekmeye dönülünce eski renk bir an görünürdü.
  if (!document.hidden && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
    root.dataset.themeChanging = ''
    clearTimeout(fadeTimer)
    // --duration-open'dan biraz uzun: geçiş bitmeden işaret kalkmasın.
    fadeTimer = setTimeout(() => delete root.dataset.themeChanging, 260)
  }
  apply(theme)
}

/** Temayı uygular, seçim yoksa sistemi izler. Dinlemeyi bitiren fonksiyonu döndürür. */
export function startTheme(): () => void {
  const system = matchMedia('(prefers-color-scheme: dark)')
  const preferred = (): Theme => choice ?? (system.matches ? 'dark' : 'light')
  const follow = () => change(preferred())
  choice = readChoice()
  try {
    // Eski düzenlenebilir ana sayfa düzeni; artık okunmuyor, iz kalmasın.
    localStorage.removeItem('paysync.home')
  } catch {
    // Depolama kapalı.
  }
  apply(preferred())
  system.addEventListener('change', follow)
  return () => system.removeEventListener('change', follow)
}

export function toggleTheme() {
  const theme = getTheme() === 'light' ? 'dark' : 'light'
  choice = theme
  try {
    localStorage.setItem(storageKey, theme)
  } catch {
    // Seçim bellekte kalır.
  }
  change(theme)
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

function getTheme(): Theme {
  return document.documentElement.dataset.theme === 'dark' ? 'dark' : 'light'
}

export const useTheme = () => useSyncExternalStore(subscribe, getTheme)
