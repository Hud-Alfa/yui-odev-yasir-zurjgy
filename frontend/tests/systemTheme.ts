let listeners = new Set<() => void>()
let dark = false
let reducedMotion = false

/** jsdom'da olmayan matchMedia'nın yerine geçer. */
export const system = {
  reset() {
    listeners = new Set()
    dark = false
    reducedMotion = false
  },
  setDark(value: boolean) {
    dark = value
    listeners.forEach((listener) => listener())
  },
  setReducedMotion(value: boolean) {
    reducedMotion = value
  },
  matchMedia: (query: string) => ({
    get matches() {
      return query.includes('reduced-motion') ? reducedMotion : dark
    },
    addEventListener: (_: string, listener: () => void) => listeners.add(listener),
    removeEventListener: (_: string, listener: () => void) => listeners.delete(listener),
  }),
}
