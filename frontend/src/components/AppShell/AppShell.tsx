import type { ReactNode } from 'react'
import { NavLink } from 'react-router'
import { texts } from '../../texts'
import { Brand } from '../Brand/Brand'
import { Button } from '../Button/Button'
import { GlassPanel } from '../GlassPanel/GlassPanel'
import { Icon, type IconName } from '../Icon/Icon'
import { Ribbon } from '../Ribbon/Ribbon'
import { ThemeSwitch } from '../ThemeSwitch/ThemeSwitch'
import styles from './AppShell.module.css'

interface AppShellProps {
  /** Yalnızca çalışan sayfalar. */
  navItems: { to: string; label: string; icon: IconName }[]
  email: string
  onSignOut: () => void
  children: ReactNode
}

export function AppShell({ navItems, email, onSignOut, children }: AppShellProps) {
  return (
    <div className={styles.shell}>
      <div className={styles.backdrop} aria-hidden="true">
        <Ribbon />
        <Ribbon />
      </div>
      <a className={styles.skip} href="#content">
        {texts.shell.skip}
      </a>
      <GlassPanel as="header" className={styles.menu}>
        <Brand />
        <nav className={styles.nav} aria-label={texts.shell.menu}>
          <ul className={styles.links}>
            {navItems.map(({ to, label, icon }) => (
              <li key={to}>
                <NavLink className={styles.link} to={to}>
                  <Icon name={icon} />
                  {label}
                </NavLink>
              </li>
            ))}
          </ul>
        </nav>
        <div className={styles.footer}>
          <div className={styles.art}>
            <Ribbon />
          </div>
          <div className={styles.session}>
            <p className={styles.email}>{email}</p>
            <div className={styles.actions}>
              <div className={styles.signOut}>
                <Button variant="outline" icon="signOut" onClick={onSignOut}>
                  {texts.shell.signOut}
                </Button>
              </div>
              <ThemeSwitch />
            </div>
          </div>
        </div>
      </GlassPanel>
      <main className={styles.content} id="content" tabIndex={-1}>
        {children}
      </main>
    </div>
  )
}
