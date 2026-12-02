import { Fragment, type ReactNode, useEffect, useId, useRef, useState } from 'react'
import { texts } from '../../texts'
import { Brand } from '../Brand/Brand'
import { Button } from '../Button/Button'
import { GlassPanel } from '../GlassPanel/GlassPanel'
import { Icon } from '../Icon/Icon'
import { Ribbon } from '../Ribbon/Ribbon'
import { ThemeSwitch } from '../ThemeSwitch/ThemeSwitch'
import styles from './AuthLayout.module.css'

export type AuthMode = 'login' | 'register'

interface AuthLayoutProps {
  mode: AuthMode
  /** Gönderim sürerken geçiş kapalıdır. */
  locked: boolean
  onModeChange: (mode: AuthMode) => void
  login: ReactNode
  register: ReactNode
}

/** Hangi formun açık olduğunu yalnızca mode belirler; animasyonun bitmesi beklenmez. */
export function AuthLayout({ mode, locked, onModeChange, login, register }: AuthLayoutProps) {
  const id = useId()
  const forms = useRef<HTMLDivElement>(null)
  const shownMode = useRef(mode)
  const copy = texts.auth[mode]
  const InfoList = mode === 'register' ? 'ol' : 'ul'

  // İçerik yalnızca geçişte canlanır, sayfa ilk açılırken canlanmaz.
  const [firstMode] = useState(mode)
  const [moved, setMoved] = useState(false)
  if (!moved && mode !== firstMode) {
    setMoved(true)
  }

  useEffect(() => {
    if (shownMode.current === mode) {
      return
    }
    shownMode.current = mode
    // Telefonda geçiş düğmesi formun altında; açılan form en baştan görünsün.
    document.documentElement.scrollTop = 0
    // Başlık hâlâ kayıyor olabilir; tarayıcı ona yetişmek için kabı kaydırmasın.
    forms.current?.querySelector<HTMLElement>(`[data-mode="${mode}"] h1`)?.focus({ preventScroll: true })
  }, [mode])

  const panes = { login, register }

  return (
    <main className={styles.page}>
      <div className={styles.backdrop}>
        <Ribbon />
        <Ribbon />
      </div>
      <GlassPanel className={styles.card}>
        <div className={styles.bar}>
          <Brand />
          <p className={styles.slogan} lang="en">
            {texts.auth.slogan}
          </p>
          <ThemeSwitch />
        </div>
        <div className={styles.stage} data-open={mode} data-moved={moved || undefined}>
          <div className={styles.forms} ref={forms}>
            {(['login', 'register'] as const).map((name) => (
              <section
                key={name}
                className={styles.pane}
                data-mode={name}
                aria-labelledby={`${id}-${name}`}
                inert={name !== mode}
              >
                <h1 className={styles.title} id={`${id}-${name}`} tabIndex={-1}>
                  {texts.auth[name].title}
                </h1>
                {panes[name]}
              </section>
            ))}
          </div>
          <div className={styles.panel}>
            <Fragment key={mode}>
              <h2 className={styles.infoTitle}>{copy.infoTitle}</h2>
              <InfoList className={styles.infoList}>
                {copy.info.map(({ icon, title, text }) => (
                  <li key={title} className={styles.infoItem}>
                    <span className={styles.infoIcon}>
                      <Icon name={icon} />
                    </span>
                    <div>
                      <p className={styles.infoName}>{title}</p>
                      <p className={styles.infoText}>{text}</p>
                    </div>
                  </li>
                ))}
              </InfoList>
            </Fragment>
            <div className={styles.art}>
              <Ribbon />
            </div>
            <div className={styles.switch}>
              <p className={styles.switchTitle}>{copy.switchTitle}</p>
              <Button
                variant="outline"
                disabled={locked}
                onClick={() => onModeChange(mode === 'login' ? 'register' : 'login')}
              >
                {copy.switchAction}
              </Button>
            </div>
          </div>
        </div>
      </GlassPanel>
    </main>
  )
}
