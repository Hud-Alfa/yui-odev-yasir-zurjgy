import { type ReactNode, useId, useState } from 'react'
import { NavLink } from 'react-router'
import { readSidebar, type SidebarState, saveSidebar } from '../../storage/sidebar'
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
  const [sidebar, setSidebar] = useState<SidebarState>(readSidebar)
  const expanded = sidebar === 'expanded'

  function toggle() {
    const next = expanded ? 'collapsed' : 'expanded'
    setSidebar(next)
    saveSidebar(next)
  }

  return (
    <div className={styles.shell} data-sidebar={sidebar}>
      <div className={styles.backdrop} aria-hidden="true">
        <Ribbon />
        <Ribbon />
      </div>
      <a className={styles.skip} href="#content">
        {texts.shell.skip}
      </a>
      <GlassPanel as="header" className={styles.menu}>
        <div className={styles.top}>
          <span className={styles.brand}>
            <Brand />
          </span>
          {/* Yalnızca masaüstünde; logonun altında durur ki daraltılınca ikisi de aynı sütunda kalsın. */}
          <button
            type="button"
            className={`${styles.link} ${styles.toggle}`}
            aria-expanded={expanded}
            aria-controls={`${id}-nav`}
            onClick={toggle}
          >
            <Icon name="chevronLeft" />
            <span className={styles.label}>{texts.shell.sidebar}</span>
          </button>
        </div>
        <nav className={styles.nav} id={`${id}-nav`} aria-label={texts.shell.menu}>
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
                      <span className={styles.label}>{label}</span>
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
              {/* Tek satırda kesilir; daraltırken satır kırılıp menü zıplamasın. */}
              <span className={styles.email} title={email}>
                {email}
              </span>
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
