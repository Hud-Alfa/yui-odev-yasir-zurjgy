import type { ApiError } from '../api/client'
import { texts } from '../texts'
import type { FieldErrors, FormFailure } from './auth/authValues'

const copy = texts.problems

/** Sunucunun title'ı değil, code'un Türkçe karşılığı gösterilir. */
export function errorMessage(error: ApiError): string {
  if (error.kind !== 'http') return copy[error.kind === 'aborted' ? 'network' : error.kind]
  if (error.status === 429) return copy.rateLimited(error.retryAfter)
  const known = error.code && copy.codes[error.code]
  if (known) return known
  return error.traceId ? `${copy.unknown} ${copy.traceId(error.traceId)}` : copy.unknown
}

/** Doğrulama hatasını formdaki alanlara bağlar; bilinmeyen alan genel mesaja düşer. */
export function formFailure<Values>(error: ApiError, messages: FieldErrors<Values>): FormFailure<Values> {
  if (error.kind === 'http' && error.code === 'VALIDATION_FAILED') {
    const fields: FieldErrors<Values> = {}
    for (const name of error.fields) {
      if (Object.hasOwn(messages, name)) fields[name as keyof Values] = messages[name as keyof Values]
    }
    if (Object.keys(fields).length > 0) return { fields }
  }
  return { message: errorMessage(error) }
}

/** 404 ve kimlik biçimi hatası (400) aynı "bulunamadı" ile gösterilir; kaydın var olup olmadığı ima edilmez. */
export const isMissing = (error: ApiError) => error.kind === 'http' && (error.status === 404 || error.status === 400)
