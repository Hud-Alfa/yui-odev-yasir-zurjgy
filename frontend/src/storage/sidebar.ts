export type SidebarState = 'collapsed' | 'expanded'

const storageKey = 'paysync.sidebar'

/** Kayıtlı değer bozuksa veya depolama kapalıysa menü açık başlar. */
export function readSidebar(): SidebarState {
  try {
    return localStorage.getItem(storageKey) === 'collapsed' ? 'collapsed' : 'expanded'
  } catch {
    return 'expanded'
  }
}

export function saveSidebar(state: SidebarState) {
  try {
    localStorage.setItem(storageKey, state)
  } catch {
    // Depolama kapalıysa seçim yalnızca bu sayfada kalır.
  }
}
