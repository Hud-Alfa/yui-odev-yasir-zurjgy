import { getMe, login, logout } from '../../api/auth'
import type { ApiResult } from '../../api/client'
import { clearPending, keepPendingOnlyFor } from '../payments/rules'
import {
  activateSession,
  createSession,
  endSession,
  getSessionState,
  setNotice,
  type User,
} from '../../storage/session'

export const homePath = (user: User) => (user.role === 'Admin' ? '/admin' : '/accounts')

/** Oturum yalnızca /me de başarılı olursa açılır. */
export async function signIn(email: string, password: string): Promise<ApiResult<User>> {
  const token = await login(email, password)
  if (!token.ok) return token
  const session = createSession(token.data)
  const me = await getMe(session)
  if (me.ok) {
    keepPendingOnlyFor(me.data.userId)
    activateSession(session, me.data)
  } else {
    // Sunucuda açılan oturum boşta kalmasın.
    endSession(session)
    void logout(session.token)
  }
  return me
}

/** Yerel oturum hemen biter; sunucu cevap vermezse kullanıcıya söylenir. */
export async function signOut() {
  const { session } = getSessionState()
  if (!session) return
  clearPending()
  endSession(session, 'signedOut')
  const result = await logout(session.token)
  // 401: sunucudaki oturum zaten kapalı.
  const closed = result.ok || (result.error.kind === 'http' && result.error.status === 401)
  if (!closed && !getSessionState().session) setNotice('logoutUnconfirmed')
}

// Doğrulama ekranına geçerken e-posta URL'ye yazılmaz, yalnızca bellekte kalır; yenilemede sorulur.
let verification: { email: string; notVerified: boolean } | null = null

export const rememberVerification = (email: string, notVerified: boolean) => {
  verification = { email, notVerified }
}
export const getVerification = () => verification
export const forgetVerification = () => {
  verification = null
}
