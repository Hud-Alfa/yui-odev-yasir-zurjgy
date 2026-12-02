import logo192 from '../../../assets/logo-192.png'
import logo48 from '../../../assets/logo-48.png'
import logo96 from '../../../assets/logo-96.png'
import styles from './Brand.module.css'

export function Wordmark() {
  return (
    <span translate="no">
      <span className={styles.pay}>Pay</span>
      <span className={styles.sync}>Sync</span>
    </span>
  )
}

/**
 * Koyu zeminde logonun arkasındaki kareyi çevredeki --logo-tile açar.
 * Ad tek parça okunur; kenar çubuğu daralıp yazı söndüğünde de simgenin adı kalır.
 */
export function Brand() {
  return (
    <span className={styles.brand} role="img" aria-label="PaySync">
      <span className={styles.tile}>
        <img src={logo48} srcSet={`${logo96} 2x, ${logo192} 4x`} width="32" height="32" alt="" />
      </span>
      <Wordmark />
    </span>
  )
}
