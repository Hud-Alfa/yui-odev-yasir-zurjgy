import { type FormEvent, useCallback, useState } from 'react'
import { useOutletContext } from 'react-router'
import { type Granularity, granularities, getAdminReport } from '../api/reports'
import { Button } from '../components/Button/Button'
import { SelectField } from '../components/SelectField/SelectField'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { TextField } from '../components/TextField/TextField'
import { ReportView } from '../features/admin/ReportView/ReportView'
import { type DayRange, type RangeErrors, rangeErrors, thisMonth, toApiRange } from '../features/dayRange'
import { errorMessage } from '../features/errorMessage'
import filterStyles from '../features/history/HistoryFilters/HistoryFilters.module.css'
import { texts } from '../texts'
import pageStyles from './AccountPages.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.reports
const granularityOptions = granularities.map((value) => ({ value, label: copy.granularities[value] }))

interface Choice extends DayRange {
  granularity: Granularity
}

/** Yönetici raporları (endpoint 34-36); varsayılan aralık İstanbul'a göre bu aydır. */
export function ReportsPage() {
  const { session } = useOutletContext<SignedIn>()
  const [form, setForm] = useState<Choice>(() => ({ ...thisMonth(), granularity: 'Daily' }))
  const [applied, setApplied] = useState(form)
  const [errors, setErrors] = useState<RangeErrors>({})
  const load = useCallback(
    (signal: AbortSignal) =>
      getAdminReport(session, toApiRange(applied), applied.granularity, signal),
    [session, applied],
  )
  const [report, retry] = useResource(load)

  // Sunucunun doğrulama hatası aynı adlı tarih alanına bağlanır.
  const serverErrors: RangeErrors = {}
  if (report.kind === 'error' && report.error.kind === 'http' && report.error.code === 'VALIDATION_FAILED') {
    for (const name of report.error.fields) if (name === 'from' || name === 'to') serverErrors[name] = copy.check
  }
  const shown = { ...serverErrors, ...errors }

  function submit(event: FormEvent) {
    event.preventDefault()
    const found = rangeErrors(form)
    setErrors(found)
    if (Object.keys(found).length === 0) setApplied({ ...form })
  }

  const field = (name: 'from' | 'to') => ({
    value: form[name],
    error: shown[name],
    onChange: (event: { target: { value: string } }) =>
      setForm((current) => ({ ...current, [name]: event.target.value })),
  })

  return (
    <div className={pageStyles.page}>
      <div className={`surface ${pageStyles.header}`}>
        <h1 className={pageStyles.title}>{copy.title}</h1>
        <p className={pageStyles.muted}>{copy.note}</p>
      </div>

      <form className={`surface ${filterStyles.form}`} aria-label={copy.form} noValidate onSubmit={submit}>
        <div className={filterStyles.fields}>
          <TextField label={copy.from} type="date" {...field('from')} />
          <TextField label={copy.to} type="date" {...field('to')} />
          <SelectField
            label={copy.granularity}
            options={granularityOptions}
            value={form.granularity}
            onChange={(event) =>
              setForm((current) => ({ ...current, granularity: event.target.value as Granularity }))
            }
          />
        </div>
        <div className={filterStyles.actions}>
          <Button type="submit" icon="check">
            {copy.apply}
          </Button>
        </div>
      </form>

      {report.kind === 'loading' && (
        <p className={`surface ${pageStyles.muted}`} role="status">
          {copy.loading}
        </p>
      )}

      {report.kind === 'error' && (
        <StatePanel
          icon="error"
          title={copy.errorTitle}
          isError
          action={Object.keys(serverErrors).length === 0 && <Button onClick={retry}>{texts.common.retry}</Button>}
        >
          {errorMessage(report.error)}
        </StatePanel>
      )}

      {report.kind === 'ready' && <ReportView report={report.data} granularity={applied.granularity} />}
    </div>
  )
}
