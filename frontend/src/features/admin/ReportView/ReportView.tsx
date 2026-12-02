import type { AdminReport, Granularity } from '../../../api/reports'
import { formatAmount } from '../../../components/Amount/formatAmount'
import { texts } from '../../../texts'
import { formatDay, formatMonth } from '../../dates'
import styles from './ReportView.module.css'

const copy = texts.reports
const money = (amount: string) => formatAmount(amount) ?? amount
const count = new Intl.NumberFormat('tr-TR')
const percent = new Intl.NumberFormat('tr-TR', { style: 'percent', maximumFractionDigits: 2 })

const periodLabel: Record<Granularity, (day: string) => string> = {
  Daily: formatDay,
  Weekly: (day) => copy.week(formatDay(day)),
  Monthly: formatMonth,
}

function Stat({ label, value, positive = false }: { label: string; value: string; positive?: boolean }) {
  return (
    <div className={styles.stat}>
      <dt className={styles.label}>{label}</dt>
      <dd className={positive ? `${styles.value} ${styles.positive}` : styles.value}>{value}</dd>
    </div>
  )
}

export function ReportView({ report, granularity }: { report: AdminReport; granularity: Granularity }) {
  const { totals, periods, stats } = report
  const nothing = stats.pending + stats.succeeded + stats.failed === 0

  return (
    <>
      {nothing && (
        <p className={`surface ${styles.note}`} role="status">
          {copy.empty}
        </p>
      )}

      <section className={`surface ${styles.section}`} aria-labelledby="report-money">
        <h2 className={styles.title} id="report-money">
          {copy.moneyTitle}
        </h2>
        <dl className={styles.stats}>
          <Stat label={copy.in} value={money(totals.in)} positive />
          <Stat label={copy.out} value={money(totals.out)} />
          <Stat label={copy.internal} value={money(totals.internalTransfers)} />
        </dl>
        <p className={styles.note}>{copy.moneyNote}</p>
      </section>

      <section className={`surface ${styles.section}`} aria-labelledby="report-stats">
        <h2 className={styles.title} id="report-stats">
          {copy.statsTitle}
        </h2>
        <dl className={styles.stats}>
          <Stat label={copy.succeeded} value={count.format(stats.succeeded)} />
          <Stat label={copy.failed} value={count.format(stats.failed)} />
          <Stat label={copy.pending} value={count.format(stats.pending)} />
          <Stat
            label={copy.successRate}
            value={stats.successRate === undefined ? copy.noRate : percent.format(stats.successRate)}
          />
        </dl>
        <p className={styles.note}>{copy.statsNote}</p>
      </section>

      <section className={`surface ${styles.section}`} aria-labelledby="report-periods">
        <h2 className={styles.title} id="report-periods">
          {copy.periodsTitle}
        </h2>
        {/* Dar ekranda tablo yatay kayar; satır başlığı ve sütun başlıkları ekran okuyucuya tabloyu anlatır. */}
        <div className={styles.scroll}>
          <table className={styles.table} aria-labelledby="report-periods">
            <thead>
              <tr>
                <th scope="col">{copy.period}</th>
                <th scope="col">{copy.in}</th>
                <th scope="col">{copy.out}</th>
                <th scope="col">{copy.internal}</th>
                <th scope="col">{copy.count}</th>
              </tr>
            </thead>
            <tbody>
              {periods.map((row) => (
                <tr key={row.periodStart}>
                  <th scope="row">
                    <time dateTime={row.periodStart}>{periodLabel[granularity](row.periodStart)}</time>
                  </th>
                  <td>{money(row.in)}</td>
                  <td>{money(row.out)}</td>
                  <td>{money(row.internalTransfers)}</td>
                  <td>{count.format(row.count)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </>
  )
}
