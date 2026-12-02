import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { AccountCard, type CardTone } from '../../components/AccountCard/AccountCard'
import { Alert } from '../../components/Alert/Alert'
import { Amount } from '../../components/Amount/Amount'
import { Brand } from '../../components/Brand/Brand'
import { Button } from '../../components/Button/Button'
import { GlassPanel } from '../../components/GlassPanel/GlassPanel'
import { NewAccountTile } from '../../components/NewAccountTile/NewAccountTile'
import { PasswordField } from '../../components/PasswordField/PasswordField'
import { Ribbon } from '../../components/Ribbon/Ribbon'
import { StatePanel } from '../../components/StatePanel/StatePanel'
import { StatusBadge } from '../../components/StatusBadge/StatusBadge'
import { TextField } from '../../components/TextField/TextField'
import { ThemeSwitch } from '../../components/ThemeSwitch/ThemeSwitch'
import { AccountsView } from '../../features/accounts/AccountsView/AccountsView'
import { emptyLogin, emptyRegister } from '../../features/auth/authValues'
import { LoginForm } from '../../features/auth/LoginForm/LoginForm'
import { RegisterForm } from '../../features/auth/RegisterForm/RegisterForm'
import { texts } from '../../texts'
import { fakeAccounts, longMessage, previewNotice } from './fakeData'
import styles from './Preview.module.css'

const tones: CardTone[] = ['bottle', 'forest', 'pebble']
const noop = () => {}
const idleTile = { step: 'idle', onStart: noop, onCancel: noop, onConfirm: noop } as const
const idleForm = { failedAttempts: 0, pending: false, onChange: noop, onSubmit: noop }

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className={styles.section}>
      <h2 className={styles.heading}>{title}</h2>
      {children}
    </section>
  )
}

/** İçeriği iki temada gösterir. */
function BothThemes({ children }: { children: ReactNode }) {
  return (
    <div className={styles.themes}>
      {(['light', 'dark'] as const).map((theme) => (
        <div key={theme} className={styles.theme} data-theme={theme}>
          <p className={styles.caption}>{theme === 'light' ? 'Açık' : 'Koyu'}</p>
          {children}
        </div>
      ))}
    </div>
  )
}

export function PreviewGallery() {
  return (
    <main className={styles.gallery}>
      <header className={styles.header}>
        <h1 className={styles.pageTitle}>Bileşenler</h1>
        <ThemeSwitch />
      </header>
      <Alert tone="warning">
        {previewNotice}. Bu sayfa yalnızca geliştirmede açılır ve API çağırmaz.
      </Alert>
      <ul className={styles.row}>
        <li>
          <Link className={styles.pageLink} to="/preview/login">
            Giriş, tam boy
          </Link>
        </li>
        <li>
          <Link className={styles.pageLink} to="/preview/register">
            Kayıt, tam boy
          </Link>
        </li>
        <li>
          <Link className={styles.pageLink} to="/preview/shell">
            Uygulama kabuğu, tam boy
          </Link>
        </li>
      </ul>

      <Section title="Marka ve cam yüzey">
        <BothThemes>
          <div className={styles.glassDemo}>
            <Ribbon />
            <GlassPanel className={styles.glass}>
              <Brand />
            </GlassPanel>
          </div>
        </BothThemes>
      </Section>

      <Section title="Düğmeler: normal, odak, pasif, gönderiliyor">
        <BothThemes>
          {(['primary', 'accent', 'outline'] as const).map((variant) => (
            <div key={variant} className={styles.row}>
              <Button variant={variant}>Normal</Button>
              <span className={styles.focused}>
                <Button variant={variant}>Odak</Button>
              </span>
              <Button variant={variant} disabled>
                Pasif
              </Button>
              <Button variant={variant} pendingLabel="Gönderiliyor">
                Gönder
              </Button>
            </div>
          ))}
        </BothThemes>
      </Section>

      <Section title="Form alanları: normal, odak, hata, pasif">
        <BothThemes>
          <TextField label="Normal" hint="Açıklama metni" defaultValue="Sahte değer" />
          <div className={styles.focused}>
            <TextField label="Odak" required={false} />
          </div>
          <TextField label="Hata" hint="Açıklama metni" defaultValue="Sahte değer" error={longMessage} />
          <TextField label="Gönderilirken değişmez" defaultValue="Sahte değer" readOnly />
          <TextField label="Pasif" defaultValue="Sahte değer" disabled />
          <PasswordField
            label="Parola"
            hint={texts.auth.fields.passwordHint}
            autoComplete="new-password"
            defaultValue="sahte-parola"
          />
          <PasswordField
            label="Parola, hata"
            autoComplete="new-password"
            error={texts.auth.validation.passwordLength}
          />
        </BothThemes>
      </Section>

      <Section title="Giriş formu: hata ve gönderiliyor">
        <BothThemes>
          <LoginForm
            {...idleForm}
            values={emptyLogin}
            failure={{
              message: `Sahte form hatası. ${longMessage}.`,
              fields: {
                email: texts.auth.validation.emailRequired,
                password: texts.auth.validation.passwordRequired,
              },
            }}
          />
          <LoginForm
            {...idleForm}
            pending
            values={{ email: 'ornek@paysync.example', password: 'sahte-parola' }}
          />
        </BothThemes>
      </Section>

      <Section title="Kayıt formu: hata">
        <BothThemes>
          <RegisterForm
            {...idleForm}
            values={emptyRegister}
            failure={{
              fields: {
                firstName: texts.auth.validation.firstName,
                lastName: texts.auth.validation.lastName,
                password: texts.auth.validation.passwordVariety,
                phone: texts.auth.validation.phone,
              },
            }}
          />
        </BothThemes>
      </Section>

      <Section title="Bildirimler ve durumlar">
        <BothThemes>
          {(['error', 'warning', 'success', 'info'] as const).map((tone) => (
            <Alert key={tone} tone={tone}>
              {longMessage}
            </Alert>
          ))}
          <StatePanel icon="wallet" title="Boş durum">
            {longMessage}
          </StatePanel>
          <StatePanel icon="error" title="Hata durumu" isError action={<Button>Tekrar dene</Button>}>
            {longMessage}
          </StatePanel>
          <div className={styles.row}>
            <StatusBadge status="Active" />
            <StatusBadge status="Passive" />
            <StatusBadge status="Closed" />
          </div>
        </BothThemes>
      </Section>

      <Section title="Tutarlar: sıfır, küsurat, üst sınır, gizli, bozuk">
        <BothThemes>
          {['0.00', '1250.50', '99999999999999999.99'].map((value) => (
            <p key={value}>
              <Amount value={value} hidden={false} />
            </p>
          ))}
          <p>
            <Amount value="1250.50" hidden />
          </p>
          <p>
            <Amount value="1250.5" hidden={false} />
          </p>
        </BothThemes>
      </Section>

      <Section title="Üç kart düzeni: aktif, pasif, kapalı ve üst sınır">
        <BothThemes>
          <div className={styles.cards}>
            {tones.map((tone, index) => (
              <AccountCard key={tone} {...fakeAccounts[index]} tone={tone} balanceHidden={false} />
            ))}
            {tones.map((tone) => (
              <AccountCard key={tone} {...fakeAccounts[4]} tone={tone} balanceHidden={false} />
            ))}
            <AccountCard {...fakeAccounts[0]} tone="bottle" balanceHidden />
          </div>
        </BothThemes>
      </Section>

      <Section title="Yeni hesap kutusu: normal, odak, onay, gönderiliyor, hata">
        <BothThemes>
          <div className={styles.cards}>
            <NewAccountTile {...idleTile} />
            <div className={styles.focused}>
              <NewAccountTile {...idleTile} />
            </div>
            <NewAccountTile {...idleTile} step="confirm" />
            <NewAccountTile {...idleTile} step="pending" />
            <NewAccountTile {...idleTile} step="confirm" error={longMessage} />
          </div>
        </BothThemes>
      </Section>

      {[0, 1, 3, 5].map((count) => (
        <Section key={count} title={`${count} hesap, seçili tema`}>
          <AccountsView
            state={{ kind: 'ready', accounts: fakeAccounts.slice(0, count) }}
            newAccount={idleTile}
          />
        </Section>
      ))}
      <Section title="Hesaplar yükleniyor, seçili tema">
        <AccountsView state={{ kind: 'loading' }} />
      </Section>
      <Section title="Hesaplar yüklenemedi, seçili tema">
        <AccountsView state={{ kind: 'error', message: longMessage, onRetry: noop }} />
      </Section>
    </main>
  )
}
