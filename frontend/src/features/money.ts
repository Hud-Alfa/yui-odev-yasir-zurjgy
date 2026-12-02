// Tutarlar number'a çevrilmez: numeric(19,2) üst sınırı Number.MAX_SAFE_INTEGER'ı aşar.
const amountPattern = /^(\d+)(?:\.(\d{1,2}))?$/

/** "1250.5" veya "1250.50" → 125050n; biçim bozuksa null. */
export function toKurus(amount: string): bigint | null {
  const match = amountPattern.exec(amount)
  return match ? BigInt(match[1]) * 100n + BigInt((match[2] ?? '').padEnd(2, '0')) : null
}

/** 125050n → "1250.50"; formatAmount'un beklediği API biçimi. */
export function fromKurus(kurus: bigint): string {
  const digits = kurus.toString().padStart(3, '0')
  return `${digits.slice(0, -2)}.${digits.slice(-2)}`
}

/**
 * Payları binde bir (yüzde 0,1) birimiyle verir; toplam tam 1000'dir.
 * En büyük kalan yöntemi: önce taban değerler, artan birimler en büyük kalana; eşitlikte listedeki sıra.
 * Toplam 0 ise null döner, çünkü oran tanımsızdır.
 */
export function shares(values: bigint[]): number[] | null {
  const total = values.reduce((sum, value) => sum + value, 0n)
  if (total <= 0n) return null
  const scaled = values.map((value) => value * 1000n)
  const units = scaled.map((value) => value / total)
  let left = 1000n - units.reduce((sum, value) => sum + value, 0n)
  const byRemainder = values
    .map((_, index) => index)
    .sort((a, b) => {
      const ra = scaled[a] % total
      const rb = scaled[b] % total
      return ra === rb ? a - b : rb > ra ? 1 : -1
    })
  for (const index of byRemainder) {
    if (left === 0n) break
    units[index] += 1n
    left -= 1n
  }
  // En çok 1000 olduğu için number güvenlidir.
  return units.map(Number)
}

/** 333 → "%33,3" */
export const formatShare = (units: number) => `%${Math.floor(units / 10)},${units % 10}`
