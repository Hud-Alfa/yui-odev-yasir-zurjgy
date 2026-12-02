import { endSession, type Session } from '../storage/session'

export type ApiError =
  /** VITE_API_URL boş veya geçersiz. */
  | { kind: 'config' }
  | { kind: 'network' }
  /** İstek iptal edildi ya da oturumu cevaptan önce bitti. */
  | { kind: 'aborted' }
  /** Başarılı cevabın gövdesi beklenen biçimde değil. */
  | { kind: 'invalid' }
  | {
      kind: 'http'
      status: number
      code?: string
      traceId?: string
      /** Doğrulama hatası olan alanların adları; sunucunun İngilizce mesajları gösterilmez. */
      fields: string[]
      retryAfter?: number
      /** Yalnızca PIN_INCORRECT cevabında. */
      remainingAttempts?: number
      /** Kayıtlı başarısız para işleminin numarası. */
      transactionReference?: string
    }

export type ApiResult<T> = { ok: true; data: T } | { ok: false; error: ApiError }

export const failure = (error: ApiError) => ({ ok: false, error }) as const
export const invalidResponse = failure({ kind: 'invalid' })

export const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value)

/** Yalnızca yolu, sorgusu ve kullanıcı bilgisi olmayan http(s) origin'i kabul eder. */
export function parseApiUrl(value: string | undefined): string | null {
  if (!value) return null
  try {
    const url = new URL(value)
    const plain =
      (url.protocol === 'http:' || url.protocol === 'https:') &&
      !url.username &&
      !url.password &&
      url.pathname === '/' &&
      !url.search &&
      !url.hash
    return plain ? url.origin : null
  } catch {
    return null
  }
}

// ?? yalnızca tanımsızda devreye girer; boş bırakılan değer hata olarak kalır.
export const apiOrigin = parseApiUrl(
  import.meta.env.VITE_API_URL ?? (import.meta.env.DEV ? 'http://localhost:8080' : undefined),
)

// Retry-After süresi dolmadan aynı istek sunucuya gitmez.
const blockedUntil = new Map<string, number>()

function parseRetryAfter(value: string | null): number | undefined {
  if (!value) return undefined
  if (/^\d+$/.test(value)) return Number.parseInt(value, 10)
  const date = Date.parse(value)
  return Number.isNaN(date) ? undefined : Math.max(0, Math.ceil((date - Date.now()) / 1000))
}

const notJson = Symbol('notJson')

function parseBody(text: string, contentType: string | null): unknown {
  if (!text) return undefined
  if (!contentType?.includes('json')) return notJson
  try {
    return JSON.parse(text)
  } catch {
    return notJson
  }
}

interface RequestOptions {
  body?: unknown
  /** Korunan istek: token eklenir, oturum bitince iptal olur, 401 bu oturumu kapatır. */
  session?: Session
  /** Yalnızca çıkış için: oturum bittikten sonra eski token'la gönderilir. */
  token?: string
  signal?: AbortSignal
  /** Yalnızca yüklemede: aynı anahtar, tekrarda aynı işlemi döndürür. */
  idempotencyKey?: string
}

/** Otomatik tekrar yapmaz. Hata fırlatmaz; sonucu ApiResult olarak döndürür. */
export async function request(
  method: 'GET' | 'POST' | 'PUT' | 'PATCH',
  path: string,
  { body, session, token = session?.token, signal: callerSignal, idempotencyKey }: RequestOptions = {},
): Promise<ApiResult<unknown>> {
  if (!apiOrigin) return failure({ kind: 'config' })
  const url = new URL(path, apiOrigin)
  // Token ayarlanan origin dışına çıkmasın.
  if (url.origin !== apiOrigin) return failure({ kind: 'config' })

  const key = `${method} ${url.pathname}`
  const until = blockedUntil.get(key) ?? 0
  if (Date.now() < until) {
    const retryAfter = Math.ceil((until - Date.now()) / 1000)
    return failure({ kind: 'http', status: 429, code: 'RATE_LIMITED', fields: [], retryAfter })
  }

  const headers: Record<string, string> = { Accept: 'application/json' }
  if (token) headers.Authorization = `Bearer ${token}`
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey
  const signals = [session?.signal, callerSignal].filter((item) => item !== undefined)
  const signal = signals.length > 1 ? AbortSignal.any(signals) : signals[0]
  const lost = () => failure(signal?.aborted ? { kind: 'aborted' } : { kind: 'network' })

  let response: Response
  let text: string
  try {
    response = await fetch(url, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      credentials: 'omit',
      cache: 'no-store',
      redirect: 'error',
      signal,
    })
    text = await response.text()
  } catch {
    return lost()
  }
  // Oturum bu arada bittiyse cevap yeni oturuma veya ekrana yansımaz.
  if (signal?.aborted) return failure({ kind: 'aborted' })

  const data = parseBody(text, response.headers.get('Content-Type'))
  if (response.ok) {
    return data === notJson ? invalidResponse : { ok: true, data }
  }

  if (response.status === 401 && session) endSession(session, 'expired')
  const retryAfter = parseRetryAfter(response.headers.get('Retry-After'))
  if (response.status === 429 && retryAfter) blockedUntil.set(key, Date.now() + retryAfter * 1000)

  const problem = isRecord(data) ? data : {}
  return failure({
    kind: 'http',
    status: response.status,
    code: typeof problem.code === 'string' ? problem.code : undefined,
    traceId: typeof problem.traceId === 'string' ? problem.traceId : undefined,
    fields: isRecord(problem.errors) ? Object.keys(problem.errors) : [],
    retryAfter,
    remainingAttempts: typeof problem.remainingAttempts === 'number' ? problem.remainingAttempts : undefined,
    transactionReference: typeof problem.transactionReference === 'string' ? problem.transactionReference : undefined,
  })
}
