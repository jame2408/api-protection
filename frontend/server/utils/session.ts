import { createError, type H3Event } from 'h3'
import type { SessionUser } from '../../shared/utils/roles'
import { clearSealed, hasCookie, prepareSealed, readSealed, type SealedCookie } from './cookies'
import { MAX_SESSION_SECONDS, sessionLifetime } from './token'

export const SESSION_COOKIE = 'apikm_session'

/** token 只存在加密的 cookie 內，任何回應都不得帶出。 */
export interface AdminSession {
  token: string
  user: SessionUser
  /** 只在 OIDC 模式，登出時讓 IdP 免再詢問。 */
  idToken?: string
}

const cookie = (maxAge: number): SealedCookie => ({ name: SESSION_COOKIE, maxAge, sameSite: 'strict', path: '/' })

/**
 * 回傳寫入工作階段的動作，讓呼叫端在 API 接受 token 之後才寫。
 * 放不下時先捨棄 idToken；仍放不下回 null，且不留任何工作階段。
 */
export async function prepareSession(
  event: H3Event, token: string, user: SessionUser, idToken?: string,
): Promise<(() => void) | null> {
  const prepare = (data: AdminSession) =>
    prepareSealed(event, cookie(sessionLifetime(user.exp, Date.now() / 1000)), data)
  const write = (idToken !== undefined ? await prepare({ token, user, idToken }) : null) ?? await prepare({ token, user })
  if (!write) await endSession(event)
  return write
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
