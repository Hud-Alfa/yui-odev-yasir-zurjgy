import { Fragment, useCallback, useRef, useState } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router'
import { getMe } from '../api/auth'
import { type Account, listAccounts } from '../api/accounts'
import type { ApiError, ApiResult } from '../api/client'
import {
  type Authorization,
  confirm,
  deposit,
  type DepositBody,
  type PaymentKind,
  prepare,
} from '../api/payments'
import type { Transaction } from '../api/transactions'
import { Alert } from '../components/Alert/Alert'
import { formatAmount } from '../components/Amount/formatAmount'
import { Button } from '../components/Button/Button'
import { StatePanel } from '../components/StatePanel/StatePanel'
import { TextField } from '../components/TextField/TextField'
import { formatDateTime } from '../features/dates'
import { errorMessage } from '../features/errorMessage'
import { type FormErrors, PaymentForm, type FormValues } from '../features/payments/PaymentForm'
import { pinInput } from '../features/payments/pinInput'
import { PinSetup } from '../features/payments/PinSetup'
import {
  clearPending,
  isDefinite,
  isPinShape,
  keepsPending,
  parseAmount,
  type PendingRecord,
  readPending,
  writePending,
} from '../features/payments/rules'
import styles from '../features/payments/Payments.module.css'
import { texts } from '../texts'
import pageStyles from './AccountPages.module.css'
import type { SignedIn } from './ProtectedLayout'
import { useResource } from './useResource'

const copy = texts.payments

type Step =
  | { name: 'form' }
  /** Yüklemede sunucu tarafında hazırlama yoktur; özet formdan gelir. */
  | { name: 'confirm'; authorization?: Authorization; body: DepositBody; accountNumber: string }
  | { name: 'done'; transaction: Transaction }
  | { name: 'failed'; message: string; reference?: string }
  | { name: 'uncertain'; record: PendingRecord; message?: string; notStored: boolean }

const money = (amount: string) => formatAmount(amount) ?? amount

function Summary({ step, kind }: { step: Extract<Step, { name: 'confirm' }>; kind: PaymentKind }) {
  const { authorization, body, accountNumber } = step
  const rows: [string, string][] = authorization
    ? [
        [copy.summary.source, authorization.sourceAccount],
        ...(kind === 'transfer'
          ? ([
              [copy.summary.destination, authorization.destinationAccount ?? ''],
              [copy.summary.recipient, authorization.recipientMaskedName ?? ''],
            ] as [string, string][])
          : []),
        [copy.summary.amount, money(authorization.amount)],
        ...(authorization.description ? ([[copy.summary.description, authorization.description]] as [string, string][]) : []),
        [copy.summary.expires, formatDateTime(authorization.expiresAt)],
      ]
    : [
        [copy.summary.account, accountNumber],
        [copy.summary.amount, money(body.amount)],
        ...(body.description ? ([[copy.summary.description, body.description]] as [string, string][]) : []),
      ]
  return (
    <dl className={styles.summary} aria-label={copy.summaryLabel}>
      {rows.map(([label, value]) => (
        <Fragment key={label}>
          <dt>{label}</dt>
          <dd className={label === copy.summary.amount ? styles.amount : undefined}>{value}</dd>
        </Fragment>
      ))}
    </dl>
  )
}

function Balances({ accounts }: { accounts: Account[] }) {
  return (
    <ul className={styles.links} aria-label={copy.checkAccounts}>
      {accounts.map((account) => (
        <li key={account.id}>
          <Link className={styles.link} to={`/accounts/${encodeURIComponent(account.id)}`}>
            {copy.accountOption(account.accountNumber, money(account.balance))}
          </Link>
        </li>
      ))}
    </ul>
  )
}

const emptyForm = (accountId = ''): FormValues => ({ accountId, destination: '', amount: '', description: '' })

/** Hazırla → özet + PIN → sonuç. Sonucu bilinmeyen onay sessionStorage'daki kayıtla aynı kimlikle yeniden sorulur. */
export function PaymentPage({ kind }: { kind: PaymentKind }) {
  const { session, user } = useOutletContext<SignedIn>()
  const [params] = useSearchParams()
  const [step, setStep] = useState<Step>(() => {
    const record = readPending(user.userId)
    return record ? { name: 'uncertain', record, notStored: false } : { name: 'form' }
  })
  const [values, setValues] = useState(() => emptyForm(params.get('account') ?? ''))
  const [errors, setErrors] = useState<FormErrors>({})
  const [message, setMessage] = useState<string>()
  const [pin, setPin] = useState('')
  const [pinError, setPinError] = useState<string>()
  const [pending, setPending] = useState(false)
  // Çift tıklama, pending ekrana yansımadan da yakalanır.
  const busy = useRef(false)

  const loadAccounts = useCallback(
    (signal: AbortSignal) => listAccounts(session, user.customerId ?? '', signal),
    [session, user.customerId],
  )
  const [accountList, reloadAccounts] = useResource(loadAccounts)
  const loadMe = useCallback((signal: AbortSignal) => getMe(session, signal), [session])
  const [meResource, reloadMe] = useResource(kind === 'deposit' ? null : loadMe)
  // Yükleme PIN istemez; /me okunmaz.
  const me = kind === 'deposit' ? ({ kind: 'skipped' } as const) : meResource
  const [pinDone, setPinDone] = useState(false)

  const active = accountList.kind === 'ready' ? accountList.data.filter((account) => account.status === 'Active') : []
  const selectedId = active.some((account) => account.id === values.accountId) ? values.accountId : (active[0]?.id ?? '')

  async function guarded(action: () => Promise<void>) {
    if (busy.current) return
    busy.current = true
    setPending(true)
    try {
      await action()
    } finally {
      busy.current = false
      setPending(false)
    }
  }

  function validate(): { body: DepositBody; destination?: string } | null {
    const next: FormErrors = {}
    const amount = parseAmount(values.amount)
    const destination = values.destination.trim()
    if (!selectedId) next.accountId = copy.noAccounts
    if (kind === 'transfer' && !/^\d{12}$/.test(destination)) next.destination = copy.validation.destination
    if (!amount) next.amount = copy.validation.amount
    setErrors(next)
    if (!amount || Object.keys(next).length > 0) return null
    const description = values.description.trim() || undefined
    return { body: { amount, currency: 'TRY', description }, destination }
  }

  function prepareFailure(error: ApiError) {
    if (error.kind === 'aborted') return
    if (error.kind === 'http' && error.code === 'VALIDATION_FAILED') {
      const fields: FormErrors = {}
      if (error.fields.includes('amount')) fields.amount = copy.validation.amountServer
      if (error.fields.includes('description')) fields.description = copy.validation.description
      if (error.fields.includes('destinationAccountNumber')) fields.destination = copy.validation.sameAccount
      if (Object.keys(fields).length > 0) return setErrors(fields)
    }
    setMessage(errorMessage(error))
  }

  const submitForm = () =>
    guarded(async () => {
      setMessage(undefined)
      const valid = validate()
      if (!valid) return
      const accountNumber = active.find((account) => account.id === selectedId)?.accountNumber ?? ''
      if (kind === 'deposit') {
        setStep({ name: 'confirm', body: valid.body, accountNumber })
        return
      }
      const result = await prepare(session, kind, {
        accountId: selectedId,
        amount: valid.body.amount,
        description: valid.body.description,
        destinationAccountNumber: valid.destination,
      })
      if (result.ok) setStep({ name: 'confirm', authorization: result.data, body: valid.body, accountNumber })
      else prepareFailure(result.error)
    })

  function settle(result: ApiResult<Transaction>, record: PendingRecord, notStored: boolean, recovery: boolean) {
    if (result.ok) {
      clearPending()
      setPin('')
      setStep({ name: 'done', transaction: result.data })
      reloadAccounts()
      return
    }
    const { error } = result
    setPin('')
    if (error.kind === 'aborted') return
    if (error.kind === 'http' && keepsPending(error)) {
      // Normal onayda yanlış PIN işlemin yapılmadığını kesinleştirir; kayıt yalnızca belirsiz sonucun tekrarında kalır.
      if (!recovery) clearPending()
      setPinError(copy.remaining(error.remainingAttempts ?? 0))
      return
    }
    if (!isDefinite(error)) {
      setStep({ name: 'uncertain', record, message: errorMessage(error), notStored })
      reloadAccounts()
      return
    }
    clearPending()
    if (error.kind === 'http' && (error.code === 'PIN_LOCKED' || error.code === 'PIN_NOT_SET')) reloadMe()
    if (error.kind === 'http' && error.transactionReference) {
      setStep({ name: 'failed', message: errorMessage(error), reference: error.transactionReference })
      reloadAccounts()
    } else {
      setMessage(errorMessage(error))
      setStep({ name: 'form' })
    }
  }

  /** Kayıt istekten önce yazılır; sayfa kapanırsa aynı kimlik kalır. PIN yazılmaz. */
  const send = (record: PendingRecord, recovery: boolean) =>
    guarded(async () => {
      setPinError(undefined)
      if ('authorizationId' in record && !isPinShape(pin)) {
        setPinError(copy.validation.pin)
        return
      }
      const stored = writePending(record)
      const result =
        'authorizationId' in record
          ? await confirm(session, record.authorizationId, record.detailsHash, pin)
          : await deposit(session, record.accountId, record.key, record.body)
      settle(result, record, !stored, recovery)
    })

  function confirmStep(current: Extract<Step, { name: 'confirm' }>) {
    const { authorization, body } = current
    // Yükleme anahtarı onayda bir kez üretilir; tekrarlar kayıttaki anahtarı kullanır.
    void send(
      authorization
        ? { userId: user.userId, authorizationId: authorization.id, detailsHash: authorization.detailsHash }
        : { userId: user.userId, accountId: selectedId, key: crypto.randomUUID(), body },
      false,
    )
  }

  const restart = () => {
    setValues(emptyForm(selectedId))
    setErrors({})
    setMessage(undefined)
    setStep({ name: 'form' })
  }

  const pinField = (
    <TextField
      label={copy.fields.pin}
      hint={copy.fields.pinHint}
      {...pinInput}
      value={pin}
      error={pinError}
      onChange={(event) => setPin(event.target.value)}
    />
  )

  function body() {
    switch (step.name) {
      case 'uncertain': {
        const { record } = step
        const isDeposit = !('authorizationId' in record)
        return (
          <section className={`surface ${styles.panel}`} aria-labelledby="uncertain-title">
            <h2 className={styles.sectionTitle} id="uncertain-title">
              {copy.uncertainTitle}
            </h2>
            <Alert tone="warning">
              <p>{copy.uncertain}</p>
              {step.message && <p>{step.message}</p>}
            </Alert>
            {step.notStored && <p className={styles.muted}>{copy.notStored}</p>}
            {accountList.kind === 'ready' && <Balances accounts={accountList.data} />}
            <form
              className={styles.form}
              noValidate
              onSubmit={(event) => {
                event.preventDefault()
                void send(record, true)
              }}
            >
              <p className={styles.muted}>
                {'authorizationId' in record ? copy.uncertainPin : copy.uncertainDeposit(money(record.body.amount))}
              </p>
              {!isDeposit && pinField}
              <Button type="submit" pendingLabel={pending && copy.asking}>
                {copy.ask}
              </Button>
            </form>
          </section>
        )
      }
      case 'done': {
        const { transaction } = step
        return (
          <section className={`surface ${styles.panel}`} aria-labelledby="result-title">
            <Alert tone="success">
              <h2 className={styles.sectionTitle} id="result-title">
                {copy.successTitle}
              </h2>
            </Alert>
            <dl className={styles.summary}>
              <dt>{copy.reference}</dt>
              <dd>{transaction.reference}</dd>
              <dt>{copy.summary.amount}</dt>
              <dd className={styles.amount}>{money(transaction.amount)}</dd>
            </dl>
            <div className={styles.actions}>
              <Link className={styles.link} to={`/transactions/${encodeURIComponent(transaction.reference)}`}>
                {copy.viewTransaction}
              </Link>
              <Link className={styles.link} to="/accounts">
                {copy.viewAccount}
              </Link>
              <Button variant="outline" onClick={restart}>
                {copy.again}
              </Button>
            </div>
          </section>
        )
      }
      case 'failed':
        return (
          <section className={`surface ${styles.panel}`} aria-labelledby="result-title">
            <h2 className={styles.sectionTitle} id="result-title">
              {copy.failedTitle}
            </h2>
            <Alert tone="error">{step.message}</Alert>
            {step.reference && (
              <Link className={styles.link} to={`/transactions/${encodeURIComponent(step.reference)}`}>
                {`${copy.reference} ${step.reference}`}
              </Link>
            )}
            <div className={styles.actions}>
              <Button variant="outline" onClick={restart}>
                {copy.again}
              </Button>
            </div>
          </section>
        )
      case 'confirm': {
        const amount = money(step.authorization?.amount ?? step.body.amount)
        return (
          <section className={`surface ${styles.panel} ${styles.confirm}`} aria-labelledby="confirm-title">
            <h2 className={styles.sectionTitle} id="confirm-title">
              {copy.summaryTitle}
            </h2>
            <Summary step={step} kind={kind} />
            <form
              className={styles.form}
              noValidate
              onSubmit={(event) => {
                event.preventDefault()
                confirmStep(step)
              }}
            >
              {step.authorization && pinField}
              <div className={styles.actions}>
                <Button type="submit" variant="accent" pendingLabel={pending && copy.sending}>
                  {copy.submit[kind](amount)}
                </Button>
                <Button
                  variant="outline"
                  disabled={pending}
                  onClick={() => {
                    clearPending()
                    setPin('')
                    setPinError(undefined)
                    setStep({ name: 'form' })
                  }}
                >
                  {copy.back}
                </Button>
              </div>
            </form>
          </section>
        )
      }
      case 'form':
        if (accountList.kind === 'loading' || me.kind === 'loading') {
          return (
            <p className={`surface ${pageStyles.muted}`} role="status">
              {copy.loading}
            </p>
          )
        }
        if (accountList.kind === 'error' || me.kind === 'error') {
          const failed = accountList.kind === 'error' ? accountList.error : me.kind === 'error' ? me.error : null
          return (
            <StatePanel
              icon="error"
              title={copy.titles[kind]}
              isError
              action={
                <Button
                  onClick={() => {
                    if (accountList.kind === 'error') reloadAccounts()
                    if (me.kind === 'error') reloadMe()
                  }}
                >
                  {texts.common.retry}
                </Button>
              }
            >
              {failed ? errorMessage(failed) : ''}
            </StatePanel>
          )
        }
        if (user.customerStatus !== 'Active') return <Alert tone="info">{copy.quickBlocked}</Alert>
        if (me.kind === 'ready' && me.data.pinStatus !== 'Set') {
          return (
            <>
            {message && <Alert tone="error">{message}</Alert>}
            <PinSetup
              session={session}
              locked={me.data.pinStatus === 'Locked'}
              onDone={() => {
                setMessage(undefined)
                setPinDone(true)
                reloadMe()
              }}
            />
            </>
          )
        }
        if (active.length === 0) return <Alert tone="info">{copy.noAccounts}</Alert>
        return (
          <>
          {pinDone && <Alert tone="success">{texts.pin.done}</Alert>}
          <PaymentForm
            kind={kind}
            accounts={active}
            values={{ ...values, accountId: selectedId }}
            errors={errors}
            message={message}
            pending={pending}
            onChange={setValues}
            onSubmit={() => void submitForm()}
          />
          </>
        )
    }
  }

  return (
    <div className={pageStyles.page}>
      <div className={`surface ${pageStyles.header}`}>
        <h1 className={pageStyles.title}>{copy.titles[kind]}</h1>
      </div>
      {body()}
    </div>
  )
}
