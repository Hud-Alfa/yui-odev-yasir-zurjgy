import styles from './Ribbon.module.css'

/**
 * Logodaki kilitlenen akıştan gelen süs; kolları kutunun üst ve sağ kenarında biter.
 * Renkleri --ribbon-a, --ribbon-b ve --ribbon-c belirler.
 */
export function Ribbon() {
  return (
    <svg className={styles.ribbon} viewBox="0 0 176 96" aria-hidden="true">
      <path
        className={styles.upper}
        d="M190-60.3 54 30.3Q39.5 40 54 49.7l10.5 7L81 45.7Q72.5 40 81 34.3L190-38.3Z"
      />
      <path className={styles.fold} d="m81 45.7-16.5 11 43.25 28.8 16.45-11Z" />
      <path className={styles.flow} d="m103.75 37.2 16.45 11L190 1.7v-22Z" />
    </svg>
  )
}
