// 登入的結果交給 API 記成安全事件（POST /api/v1/console/sessions）。
import type { H3Event } from 'h3'
import { problem } from './session'
import { callUpstream, passRetryAfter } from './upstream'

export const CONSOLE_SESSIONS_PATH = '/api/v1/console/sessions'
// 記錄是附帶動作，API 慢的時候不讓使用者跟著等滿一般逾時。
const RECORD_TIMEOUT_MS = 5_000
const MAX_HEADER_TOKEN_LENGTH = 8000

export type LoginFailure = 'state' | 'expired' | 'idp' | 'role' | 'size' | 'rejected'

export type TokenRefusal = 'INVALID_TOKEN' | 'TOKEN_REVOKED'

/** API 回 401 的原因。讀不到本文仍然是拒絕，不丟例外。 */
export async function refusal(response: Response): Promise<TokenRefusal> {
  const body = await response.json().catch(() => null) as { errorCode?: unknown } | null
  return body?.errorCode === 'TOKEN_REVOKED' ? 'TOKEN_REVOKED' : 'INVALID_TOKEN'
}

async function record(
  event: H3Event, options: { token?: string, failure?: LoginFailure },
): Promise<{ response: Response, refused?: TokenRefusal } | null> {
  try {
    const response = await callUpstream(event, CONSOLE_SESSIONS_PATH, {
      method: 'POST',
      token: options.token,
      headers: options.failure ? { 'x-console-login-failure': options.failure } : undefined,
      signal: AbortSignal.timeout(RECORD_TIMEOUT_MS),
    })
    if (response.status === 401) return { response, refused: await refusal(response) }
    await response.body?.cancel()
    return { response }
  }
  catch {
    return null
  }
}

/** 沒有 token 可送的登入失敗。不丟例外。 */
export async function recordLoginFailure(event: H3Event, failure: LoginFailure): Promise<void> {
  await record(event, { failure })
}

/**
 * 本站就擋下的 token 也送去讓 API 記錄原因，並標明已被拒：API 可能接受它（例如時鐘容許值較寬），不能記成登入成功。
 * 超過 maxLength 的不送。
 * 只有能安全放進標頭的字元才帶上，否則當作沒帶 token。
 */
export async function recordRejectedToken(event: H3Event, token: string, maxLength: number): Promise<void> {
  if (token.length > Math.min(maxLength, MAX_HEADER_TOKEN_LENGTH)) return recordLoginFailure(event, 'size')
  await record(event, { failure: 'rejected', token: /^[\w.~+/=-]+$/.test(token) ? token : undefined })
}

/** 限速不代表 token 有問題，也不代表 API 壞了。 */
function busy(event: H3Event, response: Response): never {
  passRetryAfter(event, response)
  throw problem(429, 'RATE_LIMITED')
}

/** 讓 API 驗證並記錄。回 null 代表接受，否則是拒絕原因；被限速時丟 429，其他無法確認的情況丟 502。 */
export async function verifyAndRecordLogin(event: H3Event, token: string): Promise<TokenRefusal | null> {
  const recorded = await record(event, { token })
  if (recorded?.refused) return recorded.refused
  if (recorded?.response.status === 204) return null
  // 限速由呼叫端自己造成，不能當成記錄端點故障而放行：那會讓人刻意換到一次沒有紀錄的登入。
  if (recorded?.response.status === 429) busy(event, recorded.response)

  // 記錄端點出了別的狀況：改用所有人為角色都能查的唯讀端點確認 token，登入結果不受記錄影響。
  const probe = await callUpstream(event, '/api/v1/scopes', { method: 'GET', token })
  if (probe.status === 401) return refusal(probe)
  await probe.body?.cancel()
  if (probe.status === 429) busy(event, probe)
  if (!probe.ok) throw problem(502, 'UPSTREAM_UNAVAILABLE')
  return null
}
