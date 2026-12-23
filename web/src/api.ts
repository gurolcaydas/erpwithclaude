import { useCallback, useEffect, useState } from 'react'

export class ApiError extends Error {
  constructor(public code: string, public about?: string) { super(code) }
}

export async function call<T = void>(method: string, path: string, body?: unknown): Promise<T> {
  const file = body instanceof Blob
  const response = await fetch('/api' + path, {
    method,
    headers: body === undefined ? undefined : { 'content-type': file ? 'application/octet-stream' : 'application/json' },
    body: body === undefined ? undefined : file ? body : JSON.stringify(body),
  })
  const text = await response.text()
  let data
  try { data = text ? JSON.parse(text) : undefined } catch { data = undefined }
  if (!response.ok) {
    if (response.status === 401 && path !== '/login' && path !== '/me') window.dispatchEvent(new Event('signed-out'))
    throw new ApiError(data?.detail ?? String(response.status), data?.about)
  }
  return data as T
}

export function useData<T>(path: string | null) {
  const [data, setData] = useState<T>()
  const [error, setError] = useState<unknown>()
  const [version, setVersion] = useState(0)
  useEffect(() => {
    if (path === null) return
    let current = true
    call<T>('GET', path).then(d => { if (current) { setData(d); setError(undefined) } }, e => { if (current) setError(e) })
    return () => { current = false }
  }, [path, version])
  return { data, error, reload: useCallback(() => setVersion(v => v + 1), []) }
}
