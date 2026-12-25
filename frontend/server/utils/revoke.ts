// 登出時請 API 作廢權杖（DELETE /api/v1/console/sessions）：只清 cookie 擋不住已被複製走的那一份。
import type { H3Event } from 'h3'
import { CONSOLE_SESSIONS_PATH, refusal } from './login-record'
import { callUpstream } from './upstream'

// 使用者在等登出完成。
const REVOKE_TIMEOUT_MS = 5_000
const ATTEMPTS = 2

/** 回傳 API 是否確認這個權杖已不能用。不丟例外。 */
export async function revokeToken(event: H3Event, token: string): Promise<boolean> {
  let failure = ''
  for (let attempt = 0; attempt < ATTEMPTS; attempt++) {
    try {
      const response = await callUpstream(event, CONSOLE_SESSIONS_PATH, {
        method: 'DELETE',
        token,
        signal: AbortSignal.timeout(REVOKE_TIMEOUT_MS),
      })
      if (response.status === 204) return true
      // 只有明說已作廢的 401 才算：別的 401 可能只是這個副本暫時驗不過，權杖在別處仍有效。
      if (response.status === 401 && await refusal(response) === 'TOKEN_REVOKED') return true
      if (!response.bodyUsed) response.body?.cancel().catch(() => {})
      failure = String(response.status)
    }
    catch {
      failure = 'unreachable'
    }
  }
  console.warn(`[logout] revoke failed: ${failure}`)
  return false
}
