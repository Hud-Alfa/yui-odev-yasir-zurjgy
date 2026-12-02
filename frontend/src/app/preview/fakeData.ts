import type { AccountSummary } from '../../features/accounts/AccountsView/AccountsView'

export const previewNotice = 'Önizleme, sahte veri'

// Son hesap, numeric(19,2) sütununun tutabildiği en büyük bakiyedir.
export const fakeAccounts: AccountSummary[] = [
  { id: 'fake-1', accountNumber: '481920375566', currency: 'TRY', balance: '24850.00', status: 'Active' },
  { id: 'fake-2', accountNumber: '730185529041', currency: 'TRY', balance: '1250.50', status: 'Passive' },
  { id: 'fake-3', accountNumber: '265907714832', currency: 'TRY', balance: '0.00', status: 'Closed' },
  { id: 'fake-4', accountNumber: '918346027715', currency: 'TRY', balance: '318400.75', status: 'Active' },
  {
    id: 'fake-5',
    accountNumber: '604473981250',
    currency: 'TRY',
    balance: '99999999999999999.99',
    status: 'Active',
  },
]

export const longEmail =
  'ornek.kullanici.cok.uzun.bir.adres.kullaniyor@cok-uzun-bir-alan-adi.example'
export const longMessage =
  'Uzun bir açıklama alanın altında birkaç satıra yayılır, kesilmez ve komşu alanın üstüne binmez'
