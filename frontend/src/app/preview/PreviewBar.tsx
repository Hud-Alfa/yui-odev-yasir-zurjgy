import { Link } from 'react-router'
import { previewNotice } from './fakeData'
import styles from './Preview.module.css'

interface PreviewBarProps<Value extends string> {
  label: string
  value: Value
  options: Record<Value, string>
  onChange: (value: Value) => void
  /** Telefonda altta form düğmesi varsa kutu üstte durur. */
  onTop?: boolean
}

/** Tam boy sayfalarda senaryoyu seçtirir. Sayfanın yüksekliğini değiştirmesin diye yüzer ve kapalı durur. */
export function PreviewBar<Value extends string>({
  label,
  value,
  options,
  onChange,
  onTop = false,
}: PreviewBarProps<Value>) {
  return (
    <details className={onTop ? `${styles.bar} ${styles.onTop}` : styles.bar}>
      <summary>Önizleme</summary>
      <p>{previewNotice}</p>
      <Link to="/preview">Bileşenler</Link>
      <label className={styles.choice}>
        {label}
        <select value={value} onChange={(event) => onChange(event.target.value as Value)}>
          {(Object.keys(options) as Value[]).map((option) => (
            <option key={option} value={option}>
              {options[option]}
            </option>
          ))}
        </select>
      </label>
    </details>
  )
}
