import type { Transaction, TransactionStatus } from '../../api/transactions'
import type { IconName } from '../../components/Icon/Icon'

export const statusIcons: Record<TransactionStatus, IconName> = {
  Succeeded: 'check',
  Pending: 'clock',
  Failed: 'error',
}

/** API kendi hesabını maskesiz, başkasınınkini maskeli döner; eşleşme tam numarayla yapılır. */
export function directionOf(
  transaction: Pick<Transaction, 'sourceAccount' | 'destinationAccount'>,
  own: ReadonlySet<string>,
): 'out' | 'in' | 'internal' | undefined {
  const fromOwn = own.has(transaction.sourceAccount?.accountNumber ?? '')
  const toOwn = own.has(transaction.destinationAccount?.accountNumber ?? '')
  if (fromOwn && toOwn) return 'internal'
  if (fromOwn) return 'out'
  if (toOwn) return 'in'
  return undefined
}
