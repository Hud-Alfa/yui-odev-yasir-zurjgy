import { useEffect } from 'react'
import { Navigate, Outlet, useNavigate } from 'react-router'
import { AppShell } from '../components/AppShell/AppShell'
import type { IconName } from '../components/Icon/Icon'
import { homePath, signOut } from '../features/auth/session'
import { getSessionState, setNotice, type Session, type User, useSessionState } from '../storage/session'
import { texts } from '../texts'

/** Sayfalara useOutletContext ile geçer. */
export interface SignedIn {
  session: Session
  user: User
}

const navItems: Record<User['role'], { to: string; label: string; icon: IconName }[]> = {
  Customer: [
    { to: '/accounts', label: texts.home.nav, icon: 'home' },
    { to: '/payments/transfer', label: texts.payments.titles.transfer, icon: 'arrowOut' },
    { to: '/settings', label: texts.settings.nav, icon: 'user' },
  ],
  Admin: [{ to: '/admin', label: texts.admin.nav, icon: 'user' }],
}

function SignInRedirect() {
  const navigate = useNavigate()
  useEffect(() => {
    // Çıkış veya 401 kendi bilgisini zaten bırakmıştır.
    if (!getSessionState().notice) setNotice('signInAgain')
    navigate('/login', { replace: true })
  }, [navigate])
  return null
}

/** Yalnızca yönlendirir; yetkiyi API denetler. */
export function ProtectedLayout({ allow }: { allow: User['role'] }) {
  const { session, user } = useSessionState()
  if (!session || !user) return <SignInRedirect />
  if (user.role !== allow) return <Navigate to={homePath(user)} replace />

  // key: başka bir oturumda sayfa sıfırdan kurulur, önceki kullanıcının verisi kalmaz.
  return (
    <AppShell navItems={navItems[allow]} email={user.email} onSignOut={() => void signOut()}>
      <Outlet key={session.id} context={{ session, user } satisfies SignedIn} />
    </AppShell>
  )
}
