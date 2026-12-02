import type { ReactNode } from 'react'
import styles from './GlassPanel.module.css'

interface GlassPanelProps {
  as?: 'div' | 'header' | 'section'
  className: string
  'aria-labelledby'?: string
  children: ReactNode
}

/** Metin tokenları en kötü şekil üzerindeki birleşik renkte de 4,5:1'i geçer (K56 ölçümü); yeni ton eklenirse yeniden ölçülür. */
export function GlassPanel({ as: Tag = 'div', className, children, ...rest }: GlassPanelProps) {
  return (
    <Tag className={`${styles.glass} ${className}`} {...rest}>
      {children}
    </Tag>
  )
}
