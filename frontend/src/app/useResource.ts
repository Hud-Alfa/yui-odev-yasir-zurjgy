import { useEffect, useState } from 'react'
import type { ApiError, ApiResult } from '../api/client'

export type Resource<T> = { kind: 'loading' } | { kind: 'error'; error: ApiError } | { kind: 'ready'; data: T }

/**
 * load değişince (veya retry'da) önceki istek iptal edilir ve cevabı yok sayılır;
 * böylece geç dönen eski cevap yenisinin yerine geçmez. load, useCallback ile verilmeli.
 */
export function useResource<T>(load: ((signal: AbortSignal) => Promise<ApiResult<T>>) | null) {
  const [state, setState] = useState<{ load: typeof load; attempt: number; value: Resource<T> }>({
    load,
    attempt: 0,
    value: { kind: 'loading' },
  })
  const [attempt, setAttempt] = useState(0)
  // load veya deneme değişince eski sonuç hemen düşer (render sırasında, efektten önce).
  const current =
    state.load === load && state.attempt === attempt ? state.value : ({ kind: 'loading' } as Resource<T>)

  useEffect(() => {
    if (!load) return
    const controller = new AbortController()
    void load(controller.signal).then((result) => {
      if (controller.signal.aborted || (!result.ok && result.error.kind === 'aborted')) return
      setState({ load, attempt, value: result.ok ? { kind: 'ready', data: result.data } : { kind: 'error', error: result.error } })
    })
    return () => controller.abort()
  }, [load, attempt])

  return [current, () => setAttempt((value) => value + 1)] as const
}
