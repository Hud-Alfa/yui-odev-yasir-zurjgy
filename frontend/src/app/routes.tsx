import { Navigate, type RouteObject } from 'react-router'
import { VerifyEmail } from '../features/auth/VerifyEmail/VerifyEmail'
import { AccountDetailPage } from './AccountDetailPage'
import { AdminPage } from './AdminPage'
import { AuthPage } from './AuthPage'
import { CustomerReportsPage } from './CustomerReportsPage'
import { NotFoundPage, UnexpectedErrorPage } from './ErrorPage'
import { HistoryPage } from './HistoryPage'
import { HomePage } from './HomePage'
import { PaymentPage } from './PaymentPage'
import { ProtectedLayout } from './ProtectedLayout'
import { ReportsPage } from './ReportsPage'
import { SettingsPage } from './SettingsPage'
import { TransactionPage } from './TransactionPage'

// Koşul build'de sabit false olur; dinamik import ve sahte veri paketten çıkar.
const previewRoutes: RouteObject[] = import.meta.env.DEV
  ? [{ path: '/preview/*', lazy: () => import('./preview/PreviewPage') }]
  : []

export const routes: RouteObject[] = [
  {
    errorElement: <UnexpectedErrorPage />,
    hydrateFallbackElement: <></>,
    children: [
      // Oturum varsa giriş ekranı kullanıcıyı kendi sayfasına geçirir.
      { path: '/', element: <Navigate to="/login" replace /> },
      {
        element: <AuthPage />,
        children: [
          { path: '/login', element: null },
          { path: '/register', element: null },
        ],
      },
      { path: '/verify-email', element: <VerifyEmail /> },
      {
        element: <ProtectedLayout allow="Customer" />,
        children: [
          { path: '/accounts', element: <HomePage /> },
          { path: '/accounts/:id', element: <AccountDetailPage /> },
          { path: '/transactions/:reference', element: <TransactionPage /> },
          { path: '/payments/transfer', element: <PaymentPage kind="transfer" key="transfer" /> },
          { path: '/payments/deposit', element: <PaymentPage kind="deposit" key="deposit" /> },
          { path: '/payments/withdrawal', element: <PaymentPage kind="withdrawal" key="withdrawal" /> },
          { path: '/history', element: <HistoryPage /> },
          { path: '/reports', element: <CustomerReportsPage /> },
          { path: '/settings', element: <SettingsPage /> },
        ],
      },
      {
        element: <ProtectedLayout allow="Admin" />,
        children: [
          { path: '/admin', element: <AdminPage /> },
          { path: '/admin/reports', element: <ReportsPage /> },
        ],
      },
      ...previewRoutes,
      { path: '*', element: <NotFoundPage /> },
    ],
  },
]
