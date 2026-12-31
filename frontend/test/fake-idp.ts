// 只給測試用的假 IdP 兼假 API：一次性 code、PKCE 與 client secret 都照真的檢查。
import { createHash, generateKeyPairSync, randomUUID, sign } from 'node:crypto'
import { createServer } from 'node:http'
import type { AddressInfo } from 'node:net'
import { fakeToken } from './fake-token'

export const CLIENT_ID = 'fake-web-client'
export const CLIENT_SECRET = 'fake-client-secret-for-tests-only'

interface Grant {
  accessToken: string
  nonce: string
  challenge: string
  redirectUri: string
}

export type SigningAlgorithm = 'RS256' | 'ES256' | 'ES384'

function signingKeys(algorithm: SigningAlgorithm) {
  return algorithm === 'RS256'
    ? generateKeyPairSync('rsa', { modulusLength: 2048 })
    : generateKeyPairSync('ec', { namedCurve: algorithm === 'ES256' ? 'P-256' : 'P-384' })
}

/** endSession 為 false 時 metadata 不宣告登出端點。algorithm 是 IdP 宣告並用來簽 ID token 的演算法。 */
export async function startFakeIdp(
  { endSession = true, algorithm = 'RS256' }: { endSession?: boolean, algorithm?: SigningAlgorithm } = {},
) {
  const { privateKey, publicKey } = signingKeys(algorithm)
  const foreignKey = generateKeyPairSync('rsa', { modulusLength: 2048 }).privateKey
  const grants = new Map<string, Grant>()
  const state = {
    apiStatus: 200, tokenRequests: 0, issuer: '', nonceOverride: '',
    /** metadata 的 token_endpoint_auth_methods_supported；undefined 代表不宣告。 */
    authMethods: undefined as string[] | undefined,
    clientAuth: [] as ('client_secret_basic' | 'client_secret_post')[],
    /** 距離使用者上次在 IdP 輸入憑證幾秒；null 代表 ID token 不帶 auth_time。 */
    authAge: 0 as number | null,
    /** 用 JWKS 以外的金鑰簽 ID token。 */
    forgedSignature: false,
    /** 加在 ID token 內的字元數，用來撐大它。 */
    idTokenPadding: 0,
    /** 登入紀錄端點：null 時跟著 apiStatus（200 視為 204）。 */
    sessionStatus: null as number | null,
    /** 只在 429 與 503 附上。 */
    retryAfter: null as string | null,
    records: [] as { token: string | null, failure: string | null }[],
    /** 依序套用在接下來的 DELETE；用完後照契約作廢並回 204。'hang' 代表一直不回應。 */
    revokeStatuses: [] as (number | 'hang')[],
    revocations: [] as string[],
    revoked: new Set<string>(),
    /** 紀錄端點故障到連作廢都沒檢查就回這個狀態。 */
    brokenRecord: null as number | null,
  }

  const encode = (value: unknown) => Buffer.from(JSON.stringify(value)).toString('base64url')
  const idToken = (nonce: string) => {
    const now = Math.floor(Date.now() / 1000)
    const input = `${encode({ alg: algorithm, typ: 'JWT' })}.${encode({
      iss: state.issuer, aud: CLIENT_ID, sub: 'fake-user', nonce: state.nonceOverride || nonce, iat: now, exp: now + 300,
      ...(state.authAge !== null && { auth_time: now - state.authAge }),
      ...(state.idTokenPadding > 0 && { groups: 'g'.repeat(state.idTokenPadding) }),
    })}`
    // forgedSignature 只搭配 RS256。JWS 的 ECDSA 簽章是 r‖s，不是 DER。
    const signature = sign(algorithm === 'ES384' ? 'sha384' : 'sha256', Buffer.from(input), {
      key: state.forgedSignature ? foreignKey : privateKey, dsaEncoding: 'ieee-p1363',
    })
    return `${input}.${signature.toString('base64url')}`
  }

  const server = createServer((request, response) => {
    let body = ''
    request.on('data', chunk => (body += chunk))
    request.on('end', () => {
      const reply = (status: number, value: unknown) => {
        const retryAfter = (status === 429 || status === 503) && state.retryAfter
        response.writeHead(status, {
          'content-type': 'application/json', ...(retryAfter && { 'retry-after': retryAfter }),
        }).end(JSON.stringify(value))
      }
      if (request.url === '/.well-known/openid-configuration') {
        return reply(200, {
          issuer: state.issuer,
          authorization_endpoint: `${state.issuer}/authorize`,
          token_endpoint: `${state.issuer}/token`,
          end_session_endpoint: endSession ? `${state.issuer}/logout` : undefined,
          jwks_uri: `${state.issuer}/jwks`,
          response_types_supported: ['code'],
          id_token_signing_alg_values_supported: [algorithm],
          code_challenge_methods_supported: ['S256'],
          token_endpoint_auth_methods_supported: state.authMethods,
        })
      }
      if (request.url === '/jwks') {
        return reply(200, { keys: [{ ...publicKey.export({ format: 'jwk' }), use: 'sig', alg: algorithm }] })
      }
      const bearer = request.headers.authorization?.replace('Bearer ', '') ?? null
      if (state.brokenRecord && request.url === '/api/v1/console/sessions' && request.method === 'POST') {
        return reply(state.brokenRecord, {})
      }
      if (bearer && state.revoked.has(bearer)) return reply(401, { errorCode: 'TOKEN_REVOKED', traceId: null })
      if (request.url === '/api/v1/console/sessions' && request.method === 'DELETE') {
        state.revocations.push(bearer!)
        const status = state.revokeStatuses.shift() ?? 204
        if (status === 'hang') return
        if (status !== 204) return reply(status, {})
        state.revoked.add(bearer!)
        return void response.writeHead(204).end()
      }
      if (request.url === '/api/v1/scopes') return reply(state.apiStatus, [])
      if (request.url === '/api/v1/console/sessions' && request.method === 'POST') {
        state.records.push({
          token: bearer,
          failure: request.headers['x-console-login-failure'] as string ?? null,
        })
        const status = state.sessionStatus ?? (state.apiStatus === 200 ? 204 : state.apiStatus)
        return status === 204 ? void response.writeHead(204).end() : reply(status, {})
      }
      if (request.url !== '/token') return reply(404, {})

      state.tokenRequests++
      const form = new URLSearchParams(body)
      const grant = grants.get(form.get('code') ?? '')
      grants.delete(form.get('code') ?? '')
      const challenge = createHash('sha256').update(form.get('code_verifier') ?? '').digest('base64url')
      const basic = request.headers.authorization?.startsWith('Basic ')
        ? Buffer.from(request.headers.authorization.slice(6), 'base64').toString().split(':').map(decodeURIComponent)
        : null
      const [clientId, clientSecret] = basic ?? [form.get('client_id'), form.get('client_secret')]
      state.clientAuth.push(basic ? 'client_secret_basic' : 'client_secret_post')
      if (clientId !== CLIENT_ID || clientSecret !== CLIENT_SECRET
        || !grant || grant.challenge !== challenge || grant.redirectUri !== form.get('redirect_uri')) {
        return reply(400, { error: 'invalid_grant' })
      }
      return reply(200, { access_token: grant.accessToken, token_type: 'Bearer', id_token: idToken(grant.nonce) })
    })
  })
  await new Promise<void>(resolve => server.listen(0, '127.0.0.1', resolve))
  state.issuer = `http://127.0.0.1:${(server.address() as AddressInfo).port}`

  return {
    state,
    /** 模擬使用者在 IdP 完成登入：回傳 IdP 導回的 callback 查詢字串。 */
    authorize(authorizationUrl: URL, claims: Record<string, unknown> = {}) {
      const query = authorizationUrl.searchParams
      const code = `fake-code-${randomUUID()}`
      const accessToken = fakeToken(claims)
      grants.set(code, {
        accessToken,
        nonce: query.get('nonce')!,
        challenge: query.get('code_challenge')!,
        redirectUri: query.get('redirect_uri')!,
      })
      return { code, accessToken, search: `?${new URLSearchParams({ code, state: query.get('state')! })}` }
    },
    close: () => new Promise((resolve) => {
      server.close(resolve)
      // 'hang' 留下的連線。
      server.closeAllConnections()
    }),
  }
}
