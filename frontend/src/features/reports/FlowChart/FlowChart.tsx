import { Amount } from '../../../components/Amount/Amount'
import { texts } from '../../../texts'
import { type Period, toBars } from '../clientReport'
import styles from './FlowChart.module.css'

const copy = texts.chart

interface FlowChartProps {
  periods: Period[]
  /** Dönem başlangıcından eksen etiketi. */
  label: (periodStart: string) => string
  title: string
  hidden?: boolean
  /** Sayfada aynı verinin görünür tablosu varsa gizli tablo tekrarlanmaz. */
  withTable?: boolean
  className?: string
}

/** Giriş ve çıkış sütunları; ekran okuyucu sütunlar yerine tabloyu okur. */
export function FlowChart({ periods, label, title, hidden = false, withTable = true, className = '' }: FlowChartProps) {
  const bars = toBars(periods)
  // Etiketler üst üste binmesin: en çok 12 etiket.
  const step = Math.ceil(bars.length / 12)
  return (
    <figure className={`${styles.chart} ${className}`}>
      <div className={styles.plot} aria-hidden="true">
        {bars.map((bar, index) => (
          <div className={styles.period} key={bar.periodStart}>
            <div className={styles.bars}>
              <span className={styles.in} style={{ height: `${bar.inHeight}%` }} />
              <span className={styles.out} style={{ height: `${bar.outHeight}%` }} />
            </div>
            <span className={styles.tick}>{index % step === 0 ? label(bar.periodStart) : ''}</span>
          </div>
        ))}
      </div>
      <figcaption className={styles.legend}>
        <span className={styles.key}>
          <span className={`${styles.swatch} ${styles.in}`} aria-hidden="true" />
          {copy.in}
        </span>
        <span className={styles.key}>
          <span className={`${styles.swatch} ${styles.out}`} aria-hidden="true" />
          {copy.out}
        </span>
      </figcaption>
      {withTable && (
        <table className="visually-hidden">
          <caption>{title}</caption>
          <thead>
            <tr>
              <th scope="col">{copy.period}</th>
              <th scope="col">{copy.in}</th>
              <th scope="col">{copy.out}</th>
            </tr>
          </thead>
          <tbody>
            {periods.map((period) => (
              <tr key={period.periodStart}>
                <th scope="row">{label(period.periodStart)}</th>
                <td>
                  <Amount value={period.in} hidden={hidden} />
                </td>
                <td>
                  <Amount value={period.out} hidden={hidden} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </figure>
  )
}
