import { type ReactNode, useId } from 'react'
import { GlassPanel } from '../../../components/GlassPanel/GlassPanel'
import styles from './TilePanel.module.css'

interface TilePanelProps {
  title: string
  /** Kutunun hangi hesaba ait olduğu gibi kısa bilgi. */
  subtitle?: string
  className?: string
  /** glass: dış yüzey cam; içindeki kartlar opak olur (iç içe cam yok). */
  variant?: 'surface' | 'glass'
  children: ReactNode
}

/** Ana sayfa kutularının ortak yüzeyi; başlığıyla adlandırılmış bölge olur. */
export function TilePanel({ title, subtitle, className = '', variant = 'surface', children }: TilePanelProps) {
  const id = useId()
  const content = (
    <>
      <div>
        <h2 className={styles.title} id={id}>
          {title}
        </h2>
        {subtitle && <p className={styles.muted}>{subtitle}</p>}
      </div>
      {children}
    </>
  )
  return variant === 'glass' ? (
    <GlassPanel as="section" className={`frame ${styles.panel} ${className}`} aria-labelledby={id}>
      {content}
    </GlassPanel>
  ) : (
    <section className={`surface ${styles.panel} ${className}`} aria-labelledby={id}>
      {content}
    </section>
  )
}

/** Kutu içi ikincil metin. */
export const Muted = ({ children }: { children: ReactNode }) => <p className={styles.muted}>{children}</p>
