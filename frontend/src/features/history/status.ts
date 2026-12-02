import type { TransactionStatus } from '../../api/transactions'
import type { IconName } from '../../components/Icon/Icon'

export const statusIcons: Record<TransactionStatus, IconName> = {
  Succeeded: 'check',
  Pending: 'clock',
  Failed: 'error',
}
