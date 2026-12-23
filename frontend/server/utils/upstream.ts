import { getRequestHeader, type H3Event } from 'h3'
import { forwardedFor } from './forwarded'
import { problem } from './session'

const TIMEOUT_MS = 30_000

export async function callUpstream(
  event: H3Event,
  path: string,
  options: { method: string, token: string, body?: string },
): Promise<Response> {
  const base = useRuntimeConfig(event).apiBaseUrl.replace(/\/+$/, '')
  const headers: Record<string, string> = { authorization: `Bearer ${options.token}` }
  if (options.body !== undefined) headers['content-type'] = 'application/json'
  // 保留使用者的 User-Agent，稽核紀錄才看得出是誰的瀏覽器。
  const userAgent = getRequestHeader(event, 'user-agent')
  if (userAgent) headers['user-agent'] = userAgent
  const chain = forwardedFor(getRequestHeader(event, 'x-forwarded-for'), event.node.req.socket.remoteAddress)
  if (chain) headers['x-forwarded-for'] = chain

  try {
    return await fetch(`${base}${path}`, {
      method: options.method,
      headers,
      body: options.body,
      redirect: 'error',
      signal: AbortSignal.timeout(TIMEOUT_MS),
    })
  }
  catch {
    throw problem(502, 'UPSTREAM_UNAVAILABLE')
  }
}
