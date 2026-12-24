import { HUMAN_ROLES, MACHINE_ROLES, type Role, type SessionUser } from '../../shared/utils/roles'

/** 工作階段最長 8 小時，且不超過 token 的 exp。 */
export const MAX_SESSION_SECONDS = 8 * 60 * 60

// 貼上的 token 與 IdP 簽發的 access token 上限；後者常帶很多群組，cookie 分段存放。
export const MAX_PASTED_TOKEN_LENGTH = 2500
export const MAX_ISSUED_TOKEN_LENGTH = 8000

/** IdP 使用的 claim 名稱，需與 API 的 Jwt:Claims:* 一致。 */
export interface ClaimNames {
  role: string
  tenantId: string
  consumerId: string
}

export type TokenResult
  = | { ok: true, user: SessionUser }
    | { ok: false, errorCode: 'INVALID_TOKEN' | 'UNSUPPORTED_ROLE' }

const isHuman = (role: unknown): role is Role => (HUMAN_ROLES as readonly unknown[]).includes(role)
const isMachine = (role: unknown) => (MACHINE_ROLES as readonly unknown[]).includes(role)

/** 與 API 相同：多值時只挑本系統認得的角色，必須恰好一個。 */
function issuedRole(claim: unknown): Role | null {
  const known = new Set([claim].flat().filter(r => isMachine(r) || isHuman(r)))
  const [role] = known
  return known.size === 1 && isHuman(role) ? role : null
}

/** 缺少回 null；多值或非字串回 undefined（API 會拒絕這種 token）。 */
function single(claim: unknown): string | null | undefined {
  if (claim === undefined || claim === null) return null
  const values = [claim].flat()
  if (values.length === 0) return null
  return values.length === 1 && typeof values[0] === 'string' ? values[0] : undefined
}

/**
 * 只解析宣告供介面顯示；簽章由 API 驗證，這裡的結果不能拿來做授權判斷。
 * 給了 <paramref name="idp"/> 表示 token 由 IdP 簽發。
 */
export function readToken(token: string, nowSeconds: number, idp?: ClaimNames): TokenResult {
  const invalid: TokenResult = { ok: false, errorCode: 'INVALID_TOKEN' }
  const maxLength = idp ? MAX_ISSUED_TOKEN_LENGTH : MAX_PASTED_TOKEN_LENGTH
  if (token.length > maxLength || !/^[\w-]+\.[\w-]+\.[\w-]+$/.test(token)) return invalid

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

  const role = idp ? issuedRole(claims[idp.role]) : text('role')
  if (!isHuman(role)) return { ok: false, errorCode: 'UNSUPPORTED_ROLE' }

  const tenantId = idp ? single(claims[idp.tenantId]) : text('tenantId')
  const consumerId = idp ? single(claims[idp.consumerId]) : text('consumerId')
  if (tenantId === undefined || consumerId === undefined) return invalid

  return { ok: true, user: { sub, name: text('name') ?? sub, role, tenantId, consumerId, exp } }
}

export function sessionLifetime(exp: number, nowSeconds: number): number {
  return Math.min(Math.floor(exp - nowSeconds), MAX_SESSION_SECONDS)
}
