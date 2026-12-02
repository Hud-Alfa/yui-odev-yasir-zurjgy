import type { ReactNode } from 'react'
import styles from './TilePanel.module.css'

interface TilePanelProps {
  title: string
  /** Kutunun hangi hesaba ait olduğu gibi kısa bilgi. */
  subtitle?: string
  children: ReactNode
}

/** Ana sayfa kutularının ortak yüzeyi ve başlığı. */
export function TilePanel({ title, subtitle, children }: TilePanelProps) {
  return (
    <div className={`surface ${styles.panel}`}>
      <div>
        <h2 className={styles.title}>{title}</h2>
        {subtitle && <p className={styles.muted}>{subtitle}</p>}
      </div>
      {children}
    </div>
  )
}

/** Kutu içi ikincil metin. */
export const Muted = ({ children }: { children: ReactNode }) => <p className={styles.muted}>{children}</p>
