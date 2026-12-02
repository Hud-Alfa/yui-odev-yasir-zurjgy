import type { ReactNode } from 'react'
import styles from './GlassPanel.module.css'

interface GlassPanelProps {
  as?: 'div' | 'header'
  className: string
  children: ReactNode
}

/** Üstündeki metin ana metin renginde olmalı; diğer tonlar cam üzerinde 4,5:1'in altına düşebilir. */
export function GlassPanel({ as: Tag = 'div', className, children }: GlassPanelProps) {
  return <Tag className={`${styles.glass} ${className}`}>{children}</Tag>
}
