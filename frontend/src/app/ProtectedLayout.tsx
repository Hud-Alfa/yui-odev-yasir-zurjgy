import { useEffect } from 'react'
import { Navigate, Outlet, useNavigate } from 'react-router'
import { AppShell, type NavGroup } from '../components/AppShell/AppShell'
import { homePath, signOut } from '../features/auth/session'
import { getSessionState, setNotice, type Session, type User, useSessionState } from '../storage/session'
import { texts } from '../texts'

/** Sayfalara useOutletContext ile geçer. */
export interface SignedIn {
  session: Session
  user: User
}

const sections = texts.shell.sections

// Yalnızca var olan rotalar; ödeme sayfaları hesabı kendi içinde seçtirir.
const navGroups: Record<User['role'], NavGroup[]> = {
  Customer: [
    {
      label: sections.home,
      items: [
        // end: hesap detayında Ana sayfa değil, Hesaplar ve geçmiş seçili görünür.
        { to: '/accounts', label: texts.home.nav, icon: 'home', end: true },
        { to: '/history', label: texts.historyPage.nav, icon: 'clock' },
        { to: '/reports', label: texts.customerReports.title, icon: 'chart' },
      ],
    },
    {
      label: sections.payments,
      items: [
        { to: '/payments/transfer', label: texts.payments.titles.transfer, icon: 'arrowOut' },
        { to: '/payments/deposit', label: texts.payments.titles.deposit, icon: 'arrowIn' },
        { to: '/payments/withdrawal', label: texts.payments.titles.withdrawal, icon: 'wallet' },
      ],
    },
    { label: sections.account, items: [{ to: '/settings', label: texts.settings.nav, icon: 'user' }] },
  ],
  Admin: [
    {
      label: texts.admin.section,
      items: [
        { to: '/admin', label: texts.admin.nav, icon: 'user', end: true },
        { to: '/admin/reports', label: texts.reports.nav, icon: 'chart' },
      ],
    },
  ],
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
    <AppShell
      navGroups={navGroups[allow]}
      email={user.email}
      role={texts.shell.role[allow]}
      onSignOut={() => void signOut()}
    >
      <Outlet key={session.id} context={{ session, user } satisfies SignedIn} />
    </AppShell>
  )
}
