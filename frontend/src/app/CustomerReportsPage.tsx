import { type FormEvent, useCallback, useState } from 'react'
import { useOutletContext } from 'react-router'
import { listAccounts } from '../api/accounts'
import { type Granularity, granularities } from '../api/reports'
import { formatAmount } from '../components/Amount/formatAmount'
import { Button } from '../components/Button/Button'
import { SelectField } from '../components/SelectField/SelectField'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { TextField } from '../components/TextField/TextField'
import reportStyles from '../features/admin/ReportView/ReportView.module.css'
import { istanbulDay, previousDay } from '../features/dates'
import { type DayRange, type RangeErrors, rangeErrors, thisMonth } from '../features/dayRange'
import { errorMessage } from '../features/errorMessage'
import filterStyles from '../features/history/HistoryFilters/HistoryFilters.module.css'
import { fromKurus, toKurus } from '../features/money'
import { activePeriods, buildReport, loadTransactions, maxPerAccount } from '../features/reports/clientReport'
import { FlowChart } from '../features/reports/FlowChart/FlowChart'
import { periodLabel } from '../features/reports/periodLabel'
import { texts } from '../texts'
import pageStyles from './AccountPages.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.customerReports
const presets = ['month', 'last30', 'custom'] as const
type Preset = (typeof presets)[number]
const count = new Intl.NumberFormat('tr-TR')
const money = (amount: string) => formatAmount(amount) ?? amount

interface Choice extends DayRange {
  preset: Preset
  granularity: Granularity
}

/** Bugün dahil son 30 gün (İstanbul). */
function last30(now = new Date()): DayRange {
  const to = istanbulDay(now)
  let from = to
  for (let i = 0; i < 29; i += 1) from = previousDay(from)
  return { from, to }
}

const days = ({ from, to }: DayRange) => (Date.parse(to) - Date.parse(from)) / 86_400_000 + 1

/** in - out; formatAmount negatif kabul etmediği için işaret ayrı yazılır. */
function net(inAmount: string, outAmount: string): string {
  const value = (toKurus(inAmount) ?? 0n) - (toKurus(outAmount) ?? 0n)
  const text = money(fromKurus(value < 0n ? -value : value))
  return value < 0n ? `−${text}` : text
}

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <div className={reportStyles.stat}>
      <dt className={reportStyles.label}>{label}</dt>
      <dd className={reportStyles.value}>{value}</dd>
    </div>
  )
}

/** Müşteri raporu (K55): müşteriye açık uçlardan (endpoint 30) tarayıcıda hesaplanır. */
export function CustomerReportsPage() {
  const { session, user } = useOutletContext<SignedIn>()
  const [form, setForm] = useState<Choice>(() => ({ ...thisMonth(), preset: 'month', granularity: 'Daily' }))
  const [applied, setApplied] = useState(form)
  const [errors, setErrors] = useState<RangeErrors>({})
  const [scope, setScope] = useState('all')

  const loadAccounts = useCallback(
    (signal: AbortSignal) => listAccounts(session, user.customerId ?? '', signal),
    [session, user.customerId],
  )
  const [accounts, retryAccounts] = useResource(loadAccounts)
  const list = accounts.kind === 'ready' ? accounts.data : []
  const ids = list.map((account) => account.id).join(',')
  const loadReport = useCallback(
    (signal: AbortSignal) => loadTransactions(session, ids.split(','), applied, signal),
    [session, ids, applied],
  )
  const [loaded, retryReport] = useResource(ids ? loadReport : null)

  function choosePreset(preset: Preset) {
    const range = preset === 'month' ? thisMonth() : preset === 'last30' ? last30() : { from: form.from, to: form.to }
    setForm((current) => ({ ...current, ...range, preset }))
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    const found = rangeErrors(form)
    if (!found.from && !found.to && days(form) > 366) found.to = copy.tooLong
    setErrors(found)
    if (Object.keys(found).length === 0) setApplied({ ...form })
  }

  const field = (name: 'from' | 'to') => ({
    value: form[name],
    error: errors[name],
    onChange: (event: { target: { value: string } }) =>
      setForm((current) => ({ ...current, [name]: event.target.value })),
  })

  const selected = list.find((account) => account.id === scope)
  const scopeIds = selected ? [selected.id] : list.map((account) => account.id)
  const report =
    loaded.kind === 'ready'
      ? buildReport(
          loaded.data.byAccount,
          scopeIds,
          new Set(list.map((account) => account.accountNumber)),
          applied,
          applied.granularity,
        )
      : null

  const periods = report ? activePeriods(report.periods) : []
  const failure = accounts.kind === 'error' ? accounts.error : loaded.kind === 'error' ? loaded.error : null

  return (
    <div className={pageStyles.page}>
      <div className={`surface ${pageStyles.header}`}>
        <h1 className={pageStyles.title}>{copy.title}</h1>
        <p className={pageStyles.muted}>{copy.note}</p>
      </div>

      <form className={`surface ${filterStyles.form}`} aria-label={copy.form} noValidate onSubmit={submit}>
        <div className={filterStyles.fields}>
          <SelectField
            label={copy.account}
            value={selected?.id ?? 'all'}
            options={[
              { value: 'all', label: texts.home.allAccounts },
              ...list.map((account) => ({ value: account.id, label: texts.home.accountNumber(account.accountNumber) })),
            ]}
            // Veri bütün hesaplar için okunur; hesap seçimi yeni istek atmaz.
            onChange={(event) => setScope(event.target.value)}
          />
          <SelectField
            label={copy.preset}
            value={form.preset}
            options={presets.map((value) => ({ value, label: copy.presets[value] }))}
            onChange={(event) => choosePreset(event.target.value as Preset)}
          />
          <SelectField
            label={copy.granularity}
            value={form.granularity}
            options={granularities.map((value) => ({ value, label: texts.reports.granularities[value] }))}
            onChange={(event) =>
              setForm((current) => ({ ...current, granularity: event.target.value as Granularity }))
            }
          />
          {form.preset === 'custom' && (
            <>
              <TextField label={texts.reports.from} type="date" {...field('from')} />
              <TextField label={texts.reports.to} type="date" {...field('to')} />
            </>
          )}
        </div>
        <div className={filterStyles.actions}>
          <Button type="submit" icon="check">
            {texts.reports.apply}
          </Button>
        </div>
      </form>

      {(accounts.kind === 'loading' || (ids && loaded.kind === 'loading')) && (
        <p className={`surface ${pageStyles.muted}`} role="status">
          {copy.loading}
        </p>
      )}

      {failure && (
        <StatePanel
          icon="error"
          title={texts.reports.errorTitle}
          isError
          action={
            <Button onClick={accounts.kind === 'error' ? retryAccounts : retryReport}>{texts.common.retry}</Button>
          }
        >
          {errorMessage(failure)}
        </StatePanel>
      )}

      {accounts.kind === 'ready' && list.length === 0 && (
        <StatePanel icon="wallet" title={texts.accounts.emptyTitle}>
          {copy.noAccounts}
        </StatePanel>
      )}

      {loaded.kind === 'ready' && !report && (
        <StatePanel icon="error" title={texts.reports.errorTitle} isError>
          {texts.problems.invalid}
        </StatePanel>
      )}

      {loaded.kind === 'ready' && report && (
        <>
          {loaded.data.truncated && (
            <p className={`surface ${reportStyles.note}`} role="status">
              {texts.home.truncated(maxPerAccount)}
            </p>
          )}

          <section className={`surface ${reportStyles.section}`} aria-labelledby="customer-money">
            <h2 className={reportStyles.title} id="customer-money">
              {texts.reports.moneyTitle}
            </h2>
            <dl className={reportStyles.stats}>
              <Stat label={copy.in} value={money(report.in)} />
              <Stat label={copy.out} value={money(report.out)} />
              <Stat label={copy.net} value={net(report.in, report.out)} />
              <Stat label={copy.internal} value={money(report.internal)} />
            </dl>
            <p className={reportStyles.note}>{copy.moneyNote}</p>
          </section>

          <section className={`surface ${reportStyles.section}`} aria-labelledby="customer-stats">
            <h2 className={reportStyles.title} id="customer-stats">
              {texts.reports.statsTitle}
            </h2>
            <dl className={reportStyles.stats}>
              <Stat label={texts.reports.succeeded} value={count.format(report.stats.Succeeded)} />
              <Stat label={texts.reports.failed} value={count.format(report.stats.Failed)} />
              <Stat label={texts.reports.pending} value={count.format(report.stats.Pending)} />
            </dl>
          </section>

          <section className={`surface ${reportStyles.section}`} aria-labelledby="customer-periods">
            <h2 className={reportStyles.title} id="customer-periods">
              {copy.chartTitle}
            </h2>
            {periods.length === 0 ? (
              <p className={reportStyles.note} role="status">
                {texts.reports.empty}
              </p>
            ) : (
              <>
                <FlowChart
                  className={pageStyles.chart}
                  periods={periods}
                  label={periodLabel[applied.granularity]}
                  title={copy.chartTitle}
                  withTable={false}
                />
                <div className={reportStyles.scroll}>
                  <table className={reportStyles.table} aria-labelledby="customer-periods">
                    <thead>
                      <tr>
                        <th scope="col">{texts.reports.period}</th>
                        <th scope="col">{texts.chart.in}</th>
                        <th scope="col">{texts.chart.out}</th>
                        <th scope="col">{copy.net}</th>
                        <th scope="col">{texts.reports.count}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {periods.map((row) => (
                        <tr key={row.periodStart}>
                          <th scope="row">
                            <time dateTime={row.periodStart}>{periodLabel[applied.granularity](row.periodStart)}</time>
                          </th>
                          <td>{money(row.in)}</td>
                          <td>{money(row.out)}</td>
                          <td>{net(row.in, row.out)}</td>
                          <td>{count.format(row.count)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </>
            )}
          </section>
        </>
      )}
    </div>
  )
}
