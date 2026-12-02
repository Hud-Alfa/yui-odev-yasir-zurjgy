import { type ReactNode, useId } from 'react'
import { NavLink } from 'react-router'
import { texts } from '../../texts'
import { Brand } from '../Brand/Brand'
import { Button } from '../Button/Button'
import { GlassPanel } from '../GlassPanel/GlassPanel'
import { Icon, type IconName } from '../Icon/Icon'
import { Ribbon } from '../Ribbon/Ribbon'
import { ThemeSwitch } from '../ThemeSwitch/ThemeSwitch'
import styles from './AppShell.module.css'

export interface NavGroup {
  label: string
  /** Yalnızca çalışan sayfalar. */
  items: { to: string; label: string; icon: IconName; end?: boolean }[]
}

interface AppShellProps {
  navGroups: NavGroup[]
  email: string
  role: string
  onSignOut: () => void
  children: ReactNode
}

export function AppShell({ navGroups, email, role, onSignOut, children }: AppShellProps) {
  const id = useId()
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
          {/* Başlık h2 değil: menü, sayfanın h1'inden önce gelir. */}
          {navGroups.map((group, index) => (
            <div key={group.label} className={styles.group}>
              <p className={styles.groupTitle} id={`${id}-${index}`}>
                {group.label}
              </p>
              <ul className={styles.links} aria-labelledby={`${id}-${index}`}>
                {group.items.map(({ to, label, icon, end }) => (
                  <li key={to}>
                    <NavLink className={styles.link} to={to} end={end}>
                      <Icon name={icon} />
                      {label}
                    </NavLink>
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </nav>
        <div className={styles.footer}>
          <div className={styles.art}>
            <Ribbon />
          </div>
          <div className={styles.session}>
            <p className={styles.user}>
              <span className={styles.role}>{role}</span>
              <span className={styles.email}>{email}</span>
            </p>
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
