import type { PaymentKind } from '../../api/payments'

export const paymentPath = (kind: PaymentKind, accountId?: string) =>
  `/payments/${kind}${accountId ? `?account=${encodeURIComponent(accountId)}` : ''}`
