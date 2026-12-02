import { vi } from 'vitest'

export type Handler = (init: RequestInit) => Response | Promise<Response>

/** Her çağrıda yeni Response üretir; gövde bir kez okunabilir. */
export const reply =
  (status: number, body?: unknown, headers: Record<string, string> = {}): Handler =>
  () =>
    new Response(body === undefined ? null : JSON.stringify(body), {
      status,
      headers: {
        ...(body === undefined ? {} : { 'Content-Type': status < 400 ? 'application/json' : 'application/problem+json' }),
        ...headers,
      },
    })

export const problem = (status: number, code: string, extra: Record<string, unknown> = {}) =>
  reply(status, { type: 'about:blank', title: 'Server title', status, code, traceId: 'trace-1', ...extra })

export const networkError: Handler = () => Promise.reject(new TypeError('Failed to fetch'))

/** Cevabı testin istediği anda gelen istek. */
export function deferred() {
  let resolve!: (response: Response) => void
  const handler: Handler = () => new Promise<Response>((done) => (resolve = done))
  return { handler, resolve: (make: Handler) => resolve(make({}) as Response) }
}

/**
 * "METOT /yol" anahtarına göre cevap verir. Dizi verilirse sırayla tüketilir.
 * Beklenmeyen istek 599 döner ve calls listesinde görünür.
 */
export function fakeApi(routes: Record<string, Handler | Handler[]>) {
  const queues = new Map(Object.entries(routes).map(([key, value]) => [key, [value].flat()]))
  const fetch = vi.fn(async (input: URL | string, init: RequestInit) => {
    const key = `${init.method ?? 'GET'} ${new URL(String(input)).pathname}`
    const queue = queues.get(key)
    const handler = queue && (queue.length > 1 ? queue.shift() : queue[0])
    return handler ? handler(init) : new Response(null, { status: 599 })
  })
  vi.stubGlobal('fetch', fetch)
  const calls = () =>
    fetch.mock.calls.map(([input, init]) => `${init.method ?? 'GET'} ${new URL(String(input)).pathname}`)
  return { fetch, calls }
}
