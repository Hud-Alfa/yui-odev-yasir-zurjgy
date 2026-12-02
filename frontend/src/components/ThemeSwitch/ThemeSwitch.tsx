import { toggleTheme, useTheme } from '../../storage/theme'
import { texts } from '../../texts'
import { Icon } from '../Icon/Icon'
import styles from './ThemeSwitch.module.css'

/** Duvar anahtarı: açık temada tuşun üstü, koyu temada altı basılıdır. */
export function ThemeSwitch() {
  const light = useTheme() === 'light'

  return (
    <button
      type="button"
      role="switch"
      aria-checked={light}
      aria-label={texts.theme.label}
      className={styles.switch}
      onClick={toggleTheme}
    >
      <span className={styles.plate}>
        <span className={styles.rocker}>
          <span className={styles.top}>
            <Icon name="sun" />
          </span>
          <span className={styles.bottom}>
            <Icon name="moon" />
          </span>
        </span>
      </span>
    </button>
  )
}
