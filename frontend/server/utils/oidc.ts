// 授權碼＋PKCE（ADR-036 §3）。code、state、token 不寫進日誌，也不回給瀏覽器腳本。
import { getQuery, getRequestURL, getResponseHeader, removeResponseHeader, type H3Event } from 'h3'
import * as client from 'openid-client'
import { clearSealed, hasCookie, readSealed, writeSealed, type SealedCookie } from './cookies'
import { recordLoginFailure, recordRejectedToken, verifyAndRecordLogin } from './login-record'
import { oidcEnabled } from './oidc-config'
import { safeReturnPath } from './return-path'
import { endSession, prepareSession, problem } from './session'
import { MAX_ISSUED_TOKEN_LENGTH, readToken } from './token'

const CALLBACK_PATH = '/api/auth/oidc/callback'

// IdP 導回來是跨站的最上層導覽，Strict 的 cookie 不會帶上。
const TRANSACTION: SealedCookie = { name: 'apikm_oidc', maxAge: 600, sameSite: 'lax', path: '/api/auth/oidc' }
const LOGOUT: SealedCookie = { name: 'apikm_logout', maxAge: 300, sameSite: 'strict', path: '/api/auth/oidc' }

export type LoginError = 'failed' | 'expired' | 'role' | 'size' | 'unavailable' | 'busy' | 'auth_time' | 'stale' | 'revoked' | 'idp_session'

// IdP 與本機的時鐘容許差。
const CLOCK_TOLERANCE_SECONDS = 60

const failed = (error: LoginError) => `/login?error=${error}`

let discovered: { key: string, configuration: Promise<client.Configuration> } | undefined

/** 記下 end-session 要用的 id_token；太大就不帶，IdP 會改為詢問使用者。 */
async function writeLogoutHint(event: H3Event, idToken: string | undefined): Promise<void> {
  if (!await writeSealed(event, LOGOUT, { idToken })) await writeSealed(event, LOGOUT, {})
}

/** 端點一律要求 OIDC 模式。 */
export function requireOidc(event: H3Event) {
  const config = useRuntimeConfig(event)
  if (!oidcEnabled(config)) throw problem(404, 'NOT_FOUND')
  return config
}

// 依 metadata 選 client 認證方式；沒宣告時規範的預設是 basic。
function clientAuthentication(secret: string): client.ClientAuth {
  const basic = client.ClientSecretBasic(secret)
  const post = client.ClientSecretPost(secret)
  return (idp, ...request) => {
    const methods = idp.token_endpoint_auth_methods_supported
    const usePost = methods?.includes('client_secret_post') && !methods.includes('client_secret_basic')
    return (usePost ? post : basic)(idp, ...request)
  }
}

function configuration(event: H3Event): Promise<client.Configuration> {
  const { oidc } = requireOidc(event)
  const issuer = String(oidc.issuer)
  const key = JSON.stringify([issuer, oidc.clientId, oidc.clientSecret])
  if (discovered?.key !== key) {
    const auth = clientAuthentication(String(oidc.clientSecret))
    const pending = client.discovery(new URL(issuer), String(oidc.clientId), undefined, auth, {
      execute: [
        // ID token 也用 IdP 的公鑰驗簽，不只靠 TLS。
        client.enableNonRepudiationChecks,
        // http 只會在啟動檢查放行時出現（本機測試）。
        ...(issuer.startsWith('http:') ? [client.allowInsecureRequests] : []),
      ],
    })
    discovered = { key, configuration: pending }
    // 失敗不快取，下次登入重試。
    pending.catch(() => {
      if (discovered?.configuration === pending) discovered = undefined
    })
  }
  return discovered.configuration
}

/** redirect_uri 只從設定組出，不看請求的 Host。 */
const appUrl = (event: H3Event, path: string) => new URL(path, String(useRuntimeConfig(event).appOrigin))

// 只記錯誤類別：函式庫的訊息與 cause 可能帶 IdP 回應內容。
function log(stage: string, error: unknown) {
  const { code, name } = error as { code?: unknown, name?: unknown }
  console.warn(`[oidc] ${stage} failed: ${String(code ?? name)}`)
}

/** 回傳要導向的網址。 */
export async function beginLogin(event: H3Event): Promise<string> {
  const { oidc } = requireOidc(event)
  let idp: client.Configuration
  try {
    idp = await configuration(event)
  }
  catch (error) {
    log('discovery', error)
    await recordLoginFailure(event, 'idp')
    return failed('unavailable')
  }

  const state = client.randomState()
  const nonce = client.randomNonce()
  const verifier = client.randomPKCECodeVerifier()
  await writeSealed(event, TRANSACTION, {
    state,
    nonce,
    verifier,
    returnTo: safeReturnPath(getQuery(event).returnTo),
  })

  return client.buildAuthorizationUrl(idp, {
    redirect_uri: appUrl(event, CALLBACK_PATH).href,
    scope: String(oidc.scope),
    state,
    nonce,
    max_age: String(oidc.maxAgeSeconds),
    code_challenge: await client.calculatePKCECodeChallenge(verifier),
    code_challenge_method: 'S256',
  }).href
}

/** 不能只送 max_age 就當 IdP 照做：沒有 auth_time 或太舊都不接受。 */
function staleAuthentication(authTime: number | undefined, maxAge: number): LoginError | null {
  if (authTime === undefined) return 'auth_time'
  return authTime + maxAge + CLOCK_TOLERANCE_SECONDS < Date.now() / 1000 ? 'stale' : null
}

// openid-client 收下 metadata 宣告的任何演算法，client 設定又只能指定一種，所以在這裡擋（ADR-055）。
function refuseEs256(idToken: string) {
  const header = JSON.parse(Buffer.from(idToken.split('.')[0]!, 'base64url').toString()) as { alg?: unknown }
  if (header.alg === 'ES256') throw Object.assign(new Error(), { code: 'ID_TOKEN_ES256_NOT_ACCEPTED' })
}

/** 回傳站內路徑。 */
export async function completeLogin(event: H3Event): Promise<string> {
  const { oidc } = requireOidc(event)
  const transaction = await readSealed(event, TRANSACTION)
  // 不論成敗都只用一次。
  clearSealed(event, TRANSACTION)
  const { state, nonce, verifier, returnTo } = (transaction ?? {}) as Record<string, string | undefined>
  if (!state || !nonce || !verifier) {
    await recordLoginFailure(event, 'expired')
    return failed('expired')
  }

  let tokens: client.TokenEndpointResponse & client.TokenEndpointResponseHelpers
  try {
    const current = appUrl(event, CALLBACK_PATH)
    current.search = getRequestURL(event).search
    tokens = await client.authorizationCodeGrant(await configuration(event), current, {
      expectedState: state,
      expectedNonce: nonce,
      pkceCodeVerifier: verifier,
      idTokenExpected: true,
    })
    refuseEs256(tokens.id_token!)
  }
  catch (error) {
    log('code exchange', error)
    await recordLoginFailure(event, getRequestURL(event).searchParams.get('state') === state ? 'idp' : 'state')
    return failed('failed')
  }

  const stale = staleAuthentication(tokens.claims()?.auth_time, Number(oidc.maxAgeSeconds))
  if (stale) {
    await endSession(event)
    await writeLogoutHint(event, tokens.id_token)
    await recordLoginFailure(event, 'idp')
    return failed(stale)
  }

  const result = readToken(tokens.access_token, Date.now() / 1000, {
    role: String(oidc.roleClaim),
    tenantId: String(oidc.tenantIdClaim),
    consumerId: String(oidc.consumerIdClaim),
  })
  if (!result.ok) {
    await endSession(event)
    // IdP 的工作階段還在，給使用者一條登出換帳號的路。
    await writeLogoutHint(event, tokens.id_token)
    if (result.errorCode === 'UNSUPPORTED_ROLE') {
      await recordLoginFailure(event, 'role')
      return failed('role')
    }
    await recordRejectedToken(event, tokens.access_token, MAX_ISSUED_TOKEN_LENGTH)
    return failed('failed')
  }

  const startSession = await prepareSession(event, tokens.access_token, result.user, tokens.id_token)
  if (!startSession) {
    await recordLoginFailure(event, 'size')
    await writeLogoutHint(event, tokens.id_token)
    return failed('size')
  }
  try {
    // 讓 API 驗一次簽章、issuer 與 audience，並留下登入紀錄。
    const refused = await verifyAndRecordLogin(event, tokens.access_token)
    if (refused) return failed(refused === 'TOKEN_REVOKED' ? 'revoked' : 'failed')
  }
  catch (error) {
    log('API probe', error)
    if ((error as { statusCode?: number }).statusCode !== 429) return failed('unavailable')
    const retryAfter = getResponseHeader(event, 'retry-after')
    // 秒數改放在網址；導向的回應不該再帶這個標頭。
    removeResponseHeader(event, 'retry-after')
    return retryAfter ? `${failed('busy')}&retryAfter=${encodeURIComponent(String(retryAfter))}` : failed('busy')
  }
  startSession()
  // 先前失敗留下的登出提示不能跟工作階段一起佔標頭。
  if (hasCookie(event, LOGOUT)) clearSealed(event, LOGOUT)
  return returnTo ?? '/'
}

/** 登出請求（已過 Origin 檢查）呼叫：清工作階段，並允許接下來的一次 end-session 導向。 */
export async function prepareLogout(event: H3Event, idToken: string | undefined): Promise<string> {
  await endSession(event)
  await writeLogoutHint(event, idToken)
  return '/api/auth/oidc/logout'
}

/** 回傳要導向的網址；沒有先經過登出請求就什麼都不做，避免被別的網站登出。 */
export async function endIdpSession(event: H3Event): Promise<string> {
  requireOidc(event)
  const hint = await readSealed(event, LOGOUT)
  if (!hint) return '/login'
  clearSealed(event, LOGOUT)

  try {
    const idToken = hint.idToken as string | undefined
    return client.buildEndSessionUrl(await configuration(event), {
      post_logout_redirect_uri: appUrl(event, '/login').href,
      ...(idToken && { id_token_hint: idToken }),
    }).href
  }
  catch (error) {
    // 沒有登出端點或連不上 IdP：本站已登出，但要讓使用者知道 IdP 那邊沒有。
    log('end session', error)
    return failed('idp_session')
  }
}
