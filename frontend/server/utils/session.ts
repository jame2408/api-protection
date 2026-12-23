import { createError, type H3Event } from 'h3'
import type { SessionUser } from '../../shared/utils/roles'
import { clearSealed, hasCookie, readSealed, writeSealed, type SealedCookie } from './cookies'
import { MAX_SESSION_SECONDS, sessionLifetime } from './token'

export const SESSION_COOKIE = 'apikm_session'

// 所有分段加起來必須放得進 Node 的 16 KiB 請求標頭上限。
const MAX_STORED_TOKENS = 8000

/** token 只存在加密的 cookie 內，任何回應都不得帶出。 */
export interface AdminSession {
  token: string
  user: SessionUser
  /** 只在 OIDC 模式，登出時讓 IdP 免再詢問。 */
  idToken?: string
}

const cookie = (maxAge: number): SealedCookie => ({ name: SESSION_COOKIE, maxAge, sameSite: 'strict', path: '/' })

export async function startSession(event: H3Event, token: string, user: SessionUser, idToken?: string): Promise<void> {
  const fits = idToken !== undefined && token.length + idToken.length <= MAX_STORED_TOKENS
  await writeSealed(event, cookie(sessionLifetime(user.exp, Date.now() / 1000)), {
    token,
    user,
    ...(fits && { idToken }),
  })
}

export async function endSession(event: H3Event): Promise<void> {
  clearSealed(event, cookie(MAX_SESSION_SECONDS))
}

/** 沒有有效工作階段回 null；讀取不會發新 cookie。 */
export async function readSession(event: H3Event): Promise<AdminSession | null> {
  if (!hasCookie(event, cookie(MAX_SESSION_SECONDS))) return null

  const session = await readSealed(event, cookie(MAX_SESSION_SECONDS)) as Partial<AdminSession> | null
  if (session?.token && session.user && session.user.exp > Date.now() / 1000) {
    return session as AdminSession
  }
  // 竄改或過期的 cookie 視同未登入。
  await endSession(event)
  return null
}

export function problem(statusCode: number, errorCode: string) {
  return createError({ statusCode, data: { errorCode, traceId: null } })
}
