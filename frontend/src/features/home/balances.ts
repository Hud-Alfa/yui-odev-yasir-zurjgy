import { tones } from '../accounts/tones'
import { fromKurus, shares, toKurus } from '../money'

export interface ListedAccount {
  id: string
  accountNumber: string
  currency: string
  balance: string
}

export type ListState =
  | { kind: 'loading' }
  /** onRetry yalnızca sayfada başka yeniden deneme düğmesi yoksa verilir. */
  | { kind: 'error'; onRetry?: () => void }
  | { kind: 'ready'; accounts: ListedAccount[] }

interface Row {
  id: string
  accountNumber: string
  balance: string
  /** Kart rengiyle aynı; API sırasından gelir. */
  tone: string
  share?: number
}

/** Yalnızca TRY hesapları toplanır (kapalılar dahil). Bozuk tutar varsa null. */
export function summarize(accounts: ListedAccount[]): { total: string; rows: Row[]; hasShares: boolean } | null {
  const listed = accounts
    .map((account, index) => ({ ...account, tone: tones[index % tones.length], kurus: toKurus(account.balance) }))
    .filter((account) => account.currency === 'TRY')
  if (listed.some((account) => account.kurus === null)) return null
  const values = listed.map((account) => account.kurus!)
  const units = shares(values)
  return {
    total: fromKurus(values.reduce((sum, value) => sum + value, 0n)),
    rows: listed.map(({ id, accountNumber, balance, tone }, index) => ({
      id,
      accountNumber,
      balance,
      tone,
      share: units?.[index],
    })),
    hasShares: units !== null,
  }
}
