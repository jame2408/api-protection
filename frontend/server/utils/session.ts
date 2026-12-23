import { clearSession, createError, getCookie, sealSession, setCookie, unsealSession, type H3Event, type SessionConfig } from 'h3'
import type { SessionUser } from '../../shared/utils/roles'
import { MAX_SESSION_SECONDS, sessionLifetime } from './token'

export const SESSION_COOKIE = 'apikm_session'

/** token 只存在加密的 cookie 內，任何回應都不得帶出。 */
export interface AdminSession {
  token: string
  user: SessionUser
}

function sessionConfig(event: H3Event, maxAge: number): SessionConfig {
  const config = useRuntimeConfig(event)
  return {
    name: SESSION_COOKIE,
    password: config.sessionPassword,
    maxAge,
    // 不接受以 header 帶入工作階段。
    sessionHeader: false,
    cookie: {
      httpOnly: true,
      sameSite: 'strict',
      secure: String(config.cookieSecure) !== 'false',
      path: '/',
    },
  }
}

export async function startSession(event: H3Event, token: string, user: SessionUser): Promise<void> {
  const config = sessionConfig(event, sessionLifetime(user.exp, Date.now() / 1000))
  // 一律建立新工作階段：useSession 會沿用舊 cookie 的建立時間與效期。
  event.context.sessions = {
    ...event.context.sessions,
    [SESSION_COOKIE]: { id: crypto.randomUUID(), createdAt: Date.now(), data: { token, user } },
  }
  const sealed = await sealSession(event, config)
  setCookie(event, SESSION_COOKIE, sealed, { ...config.cookie, maxAge: config.maxAge })
}

export async function endSession(event: H3Event): Promise<void> {
  await clearSession(event, sessionConfig(event, MAX_SESSION_SECONDS))
}

/** 沒有有效工作階段回 null；讀取不會發新 cookie。 */
export async function readSession(event: H3Event): Promise<AdminSession | null> {
  const sealed = getCookie(event, SESSION_COOKIE)
  if (!sealed) return null

  try {
    const { data } = await unsealSession(event, sessionConfig(event, MAX_SESSION_SECONDS), sealed)
    const session = data as Partial<AdminSession> | undefined
    if (session?.token && session.user && session.user.exp > Date.now() / 1000) {
      return session as AdminSession
    }
  }
  catch {
    // 竄改或過期的 cookie 視同未登入。
  }
  await endSession(event)
  return null
}

export function problem(statusCode: number, errorCode: string) {
  return createError({ statusCode, data: { errorCode, traceId: null } })
}
