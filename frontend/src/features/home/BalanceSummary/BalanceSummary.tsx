import { Amount } from '../../../components/Amount/Amount'
import { Button } from '../../../components/Button/Button'
import { texts } from '../../../texts'
import { formatShare } from '../../money'
import { type ListState, summarize } from '../balances'
import { Muted, TilePanel } from '../TilePanel/TilePanel'
import styles from './BalanceSummary.module.css'

const copy = texts.home

/** Yükleniyor ve hata durumları; bildirimi hesap kartları kutusu yapar, burada tekrar edilmez. */
function Waiting({ state }: { state: Exclude<ListState, { kind: 'ready' }> }) {
  if (state.kind === 'loading') return <Muted>{copy.loading}</Muted>
  return (
    <div className={styles.waiting}>
      <Muted>{copy.listFailed}</Muted>
      {state.onRetry && (
        <Button variant="outline" onClick={state.onRetry}>
          {texts.common.retry}
        </Button>
      )}
    </div>
  )
}

interface SummaryProps {
  state: ListState
  hidden: boolean
}

export function TotalBalance({ state, hidden }: SummaryProps) {
  const summary = state.kind === 'ready' ? summarize(state.accounts) : null
  return (
    <TilePanel title={copy.tileTitles.total}>
      {state.kind !== 'ready' ? (
        <Waiting state={state} />
      ) : summary ? (
        <>
          <p className={styles.total}>
            <Amount value={summary.total} hidden={hidden} />
          </p>
          <Muted>{copy.totalNote}</Muted>
        </>
      ) : (
        <Muted>{texts.amount.invalid}</Muted>
      )}
    </TilePanel>
  )
}

export function Distribution({ state, hidden }: SummaryProps) {
  const summary = state.kind === 'ready' ? summarize(state.accounts) : null
  return (
    <TilePanel title={copy.tileTitles.distribution}>
      {state.kind !== 'ready' ? (
        <Waiting state={state} />
      ) : !summary ? (
        <Muted>{texts.amount.invalid}</Muted>
      ) : summary.rows.length === 0 ? (
        <Muted>{copy.noAccounts}</Muted>
      ) : (
        <>
          {summary.hasShares ? (
            // Aynı bilgi aşağıdaki listede metin olarak var.
            <div className={styles.bar} aria-hidden="true">
              {summary.rows.map(
                (row) =>
                  row.share !== 0 && (
                    <span key={row.id} className={styles[row.tone]} style={{ width: `${row.share! / 10}%` }} />
                  ),
              )}
            </div>
          ) : (
            <Muted>{copy.noShares}</Muted>
          )}
          <ul className={styles.rows} aria-label={copy.sharesLabel}>
            {summary.rows.map((row) => (
              <li key={row.id} className={styles.row}>
                <span className={`${styles.swatch} ${styles[row.tone]}`} aria-hidden="true" />
                <span className={styles.number}>{copy.accountNumber(row.accountNumber)}</span>
                <span className={styles.amount}>
                  <Amount value={row.balance} hidden={hidden} />
                </span>
                {row.share !== undefined && <span className={styles.share}>{formatShare(row.share)}</span>}
              </li>
            ))}
          </ul>
          <Muted>{copy.totalNote}</Muted>
        </>
      )}
    </TilePanel>
  )
}
