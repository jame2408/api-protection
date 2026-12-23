import { HUMAN_ROLES, type Role, type SessionUser } from '../../shared/utils/roles'

/** 工作階段最長 8 小時，且不超過 token 的 exp。 */
export const MAX_SESSION_SECONDS = 8 * 60 * 60

// 加密後的 cookie 必須放得進瀏覽器的 4 KiB 上限。
const MAX_TOKEN_LENGTH = 2500

export type TokenResult
  = | { ok: true, user: SessionUser }
    | { ok: false, errorCode: 'INVALID_TOKEN' | 'UNSUPPORTED_ROLE' }

/**
 * 只解析宣告供介面顯示；簽章由 API 驗證，這裡的結果不能拿來做授權判斷。
 */
export function readToken(token: string, nowSeconds: number): TokenResult {
  const invalid: TokenResult = { ok: false, errorCode: 'INVALID_TOKEN' }
  if (token.length > MAX_TOKEN_LENGTH || !/^[\w-]+\.[\w-]+\.[\w-]+$/.test(token)) return invalid

  let claims: Record<string, unknown>
  try {
    claims = JSON.parse(Buffer.from(token.split('.')[1]!, 'base64url').toString('utf8'))
  }
  catch {
    return invalid
  }

  const text = (name: string) => (typeof claims?.[name] === 'string' ? (claims[name] as string) : null)
  const sub = text('sub')
  const exp = claims?.exp
  if (!sub || typeof exp !== 'number' || exp <= nowSeconds) return invalid

  const role = text('role')
  if (!role || !(HUMAN_ROLES as readonly string[]).includes(role)) return { ok: false, errorCode: 'UNSUPPORTED_ROLE' }

  return {
    ok: true,
    user: {
      sub,
      name: text('name') ?? sub,
      role: role as Role,
      tenantId: text('tenantId'),
      consumerId: text('consumerId'),
      exp,
    },
  }
}

export function sessionLifetime(exp: number, nowSeconds: number): number {
  return Math.min(Math.floor(exp - nowSeconds), MAX_SESSION_SECONDS)
}
