/** API'nin "1250.50" tutarını "₺1.250,50" yapar. Değer kaybı olmasın diye sayıya çevrilmez. */
export function formatAmount(amount: string): string | null {
  const match = /^(\d+)\.(\d{2})$/.exec(amount)
  return match && `₺${match[1].replace(/\B(?=(\d{3})+$)/g, '.')},${match[2]}`
}
