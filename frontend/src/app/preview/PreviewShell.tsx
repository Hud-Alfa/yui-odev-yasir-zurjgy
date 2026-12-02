import { useState } from 'react'
import { AppShell } from '../../components/AppShell/AppShell'
import type { NewAccountTileProps } from '../../components/NewAccountTile/NewAccountTile'
import { type AccountsState, AccountsView } from '../../features/accounts/AccountsView/AccountsView'
import { texts } from '../../texts'
import { fakeAccounts, longEmail } from './fakeData'
import { PreviewBar } from './PreviewBar'

const scenarios = {
  '0': '0 hesap',
  '1': '1 hesap',
  '3': '3 hesap',
  '5': '5 hesap',
  loading: 'Yükleniyor',
  error: 'Hata',
}

export function PreviewShell() {
  const [scenario, setScenario] = useState<keyof typeof scenarios>('3')
  const [added, setAdded] = useState(0)
  const [step, setStep] = useState<NewAccountTileProps['step']>('idle')

  function select(next: keyof typeof scenarios) {
    setScenario(next)
    setAdded(0)
  }

  let state: AccountsState
  if (scenario === 'loading') {
    state = { kind: 'loading' }
  } else if (scenario === 'error') {
    state = {
      kind: 'error',
      message: 'Sahte hata. Bağlantınızı kontrol edip tekrar deneyin.',
      onRetry: () => select('3'),
    }
  } else {
    const opened = Array.from({ length: added }, (_, index) => ({
      ...fakeAccounts[2],
      id: `fake-new-${index}`,
      accountNumber: `55000000000${index % 10}`,
      status: 'Active' as const,
    }))
    const existing = { '0': 0, '1': 1, '3': 3, '5': 5 }[scenario]
    state = { kind: 'ready', accounts: [...fakeAccounts.slice(0, existing), ...opened] }
  }

  return (
    <>
      <AppShell
        navGroups={[
          { label: texts.shell.sections.home, items: [{ to: '/preview/shell', label: texts.accounts.title, icon: 'wallet' }] },
        ]}
        email={longEmail}
        role={texts.shell.role.Customer}
        onSignOut={() => {}}
      >
        <AccountsView
          state={state}
          newAccount={{
            step,
            onStart: () => setStep('confirm'),
            onCancel: () => setStep('idle'),
            onConfirm: () => {
              setStep('pending')
              setTimeout(() => {
                setAdded((count) => count + 1)
                setStep('idle')
              }, 1500)
            },
          }}
        />
      </AppShell>
      <PreviewBar label="Durum" value={scenario} options={scenarios} onChange={select} />
    </>
  )
}
