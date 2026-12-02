import { type ReactNode, useId } from 'react'
import styles from './TilePanel.module.css'

interface TilePanelProps {
  title: string
  /** Kutunun hangi hesaba ait olduğu gibi kısa bilgi. */
  subtitle?: string
  className?: string
  children: ReactNode
}

/** Ana sayfa kutularının ortak yüzeyi; başlığıyla adlandırılmış bölge olur. */
export function TilePanel({ title, subtitle, className = '', children }: TilePanelProps) {
  const id = useId()
  return (
    <section className={`surface ${styles.panel} ${className}`} aria-labelledby={id}>
      <div>
        <h2 className={styles.title} id={id}>
          {title}
        </h2>
        {subtitle && <p className={styles.muted}>{subtitle}</p>}
      </div>
      {children}
    </section>
  )
}

/** Kutu içi ikincil metin. */
export const Muted = ({ children }: { children: ReactNode }) => <p className={styles.muted}>{children}</p>
