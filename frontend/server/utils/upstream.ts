import { getRequestHeader, setResponseHeader, type H3Event } from 'h3'
import { parseRetryAfter } from '../../shared/utils/errors'
import { forwardedFor } from './forwarded'
import { fetchWithHeaderTimeout } from './relay'
import { problem } from './session'

const HEADER_TIMEOUT_MS = 30_000

export async function callUpstream(
  event: H3Event,
  path: string,
  options: { method: string, token?: string, headers?: Record<string, string>, body?: string, signal?: AbortSignal },
): Promise<Response> {
  const base = useRuntimeConfig(event).apiBaseUrl.replace(/\/+$/, '')
  const headers: Record<string, string> = { ...options.headers }
  if (options.token !== undefined) headers.authorization = `Bearer ${options.token}`
  if (options.body !== undefined) headers['content-type'] = 'application/json'
  // 保留使用者的 User-Agent，稽核紀錄才看得出是誰的瀏覽器。
  const userAgent = getRequestHeader(event, 'user-agent')
  if (userAgent) headers['user-agent'] = userAgent
  const chain = forwardedFor(getRequestHeader(event, 'x-forwarded-for'), event.node.req.socket.remoteAddress)
  if (chain) headers['x-forwarded-for'] = chain

  try {
    return await fetchWithHeaderTimeout(`${base}${path}`, {
      method: options.method,
      headers,
      body: options.body,
      redirect: 'error',
      signal: options.signal,
    }, HEADER_TIMEOUT_MS)
  }
  catch {
    throw problem(502, 'UPSTREAM_UNAVAILABLE')
  }
}

/** 只有限速與暫時無法服務時，才把「多久後再試」交給瀏覽器。 */
export function passRetryAfter(event: H3Event, response: Response): void {
  const seconds = parseRetryAfter(response.headers.get('retry-after'))
  if (seconds && (response.status === 429 || response.status === 503)) setResponseHeader(event, 'retry-after', seconds)
}
