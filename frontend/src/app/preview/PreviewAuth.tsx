import { useState } from 'react'
import { useMatch, useNavigate } from 'react-router'
import { AuthScreen } from '../../features/auth/AuthScreen/AuthScreen'
import { longMessage } from './fakeData'
import { PreviewBar } from './PreviewBar'

const scenarios = {
  message: 'Form hatası',
  field: 'Alan hatası',
  slow: '4 saniye sürsün, sonra hata',
}

export function PreviewAuth() {
  const navigate = useNavigate()
  const mode = useMatch('/preview/register') ? 'register' : 'login'
  const [scenario, setScenario] = useState<keyof typeof scenarios>('message')

  async function fail() {
    if (scenario === 'slow') await new Promise((resolve) => setTimeout(resolve, 4000))
    return scenario === 'field'
      ? { fields: { email: longMessage } }
      : { message: `Sahte hata. ${longMessage}.` }
  }

  return (
    <>
      <AuthScreen
        mode={mode}
        onModeChange={(next) => navigate(`/preview/${next}`)}
        onLogin={fail}
        onRegister={fail}
      />
      <PreviewBar onTop label="Gönderim" value={scenario} options={scenarios} onChange={setScenario} />
    </>
  )
}
