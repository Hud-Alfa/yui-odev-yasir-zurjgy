import { useSyncExternalStore } from 'react'

export interface Limits {
  /** Kişisel limit yoksa null. */
  personal: string | null
  system: string
  effective: string
}

export interface User {
  userId: string
  email: string
  role: 'Customer' | 'Admin'
  customerId?: string
  customerStatus?: string
  /** Girişteki değerdir; PIN ve limit ekranları /me'yi yeniden okur. */
  pinStatus?: 'NotSet' | 'Set' | 'Locked'
  limits?: Limits
}

/** Bir girişin token'ı. Oturum bitince signal iptal olur; o oturumun istekleri ve geç cevapları düşer. */
export interface Session {
  readonly id: number
  readonly token: string
  readonly signal: AbortSignal
}

/** Giriş ekranında oturumun neden kapandığını anlatır. */
export type Notice = 'signedOut' | 'logoutUnconfirmed' | 'expired' | 'signInAgain'

interface SessionState {
  session: Session | null
  user: User | null
  notice: Notice | null
}

// Token yalnızca burada, bellekte durur; sayfa yenilenince kaybolur.
let state: SessionState = { session: null, user: null, notice: null }
let nextId = 1
const controllers = new WeakMap<Session, AbortController>()
const listeners = new Set<() => void>()

function set(next: SessionState) {
  state = next
  listeners.forEach((listener) => listener())
}

export function createSession(token: string): Session {
  const controller = new AbortController()
  const session = { id: nextId++, token, signal: controller.signal }
  controllers.set(session, controller)
  return session
}

export function activateSession(session: Session, user: User) {
  if (session.signal.aborted) return
  if (state.session) endSession(state.session)
  set({ session, user, notice: null })
}

/** Oturumun isteklerini iptal eder; yalnızca hâlâ geçerli oturumsa kullanıcıyı da çıkarır. */
export function endSession(session: Session, notice?: Notice) {
  controllers.get(session)?.abort()
  if (state.session === session) {
    set({ session: null, user: null, notice: notice ?? state.notice })
  }
}

export function setNotice(notice: Notice | null) {
  if (state.notice !== notice) set({ ...state, notice })
}

export const getSessionState = () => state

function subscribe(listener: () => void) {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

export const useSessionState = () => useSyncExternalStore(subscribe, getSessionState)
