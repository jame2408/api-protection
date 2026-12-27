import { createApp, createRouter, eventHandler, toWebHandler, type EventHandler } from 'h3'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { oidcProblems } from '../server/utils/oidc-config'
import { safeReturnPath } from '../server/utils/return-path'
import { CLIENT_ID, CLIENT_SECRET, startFakeIdp, type SigningAlgorithm } from './fake-idp'
import { fakeToken } from './fake-token'

const APP = 'http://app.example.test'

let idp: Awaited<ReturnType<typeof startFakeIdp>>
let handle: (request: Request) => Promise<Response>
const config = {
  sessionPassword: 'fake-session-password-for-tests-only-0000',
  cookieSecure: false,
  apiBaseUrl: '',
  appOrigin: APP,
  oidc: {
    issuer: '', clientId: CLIENT_ID, clientSecret: CLIENT_SECRET, scope: 'openid profile',
    roleClaim: 'role', tenantIdClaim: 'tenantId', consumerIdClaim: 'consumerId',
    maxAgeSeconds: 43200 as unknown,
  },
}

beforeAll(async () => {
  idp = await startFakeIdp()
  config.apiBaseUrl = idp.state.issuer
  config.oidc.issuer = idp.state.issuer
  vi.stubGlobal('useRuntimeConfig', () => config)
  vi.stubGlobal('defineEventHandler', eventHandler)

  const route = async (path: string) => ((await import(path)) as { default: EventHandler }).default
  const router = createRouter()
    .get('/api/auth/oidc/login', await route('../server/api/auth/oidc/login.get'))
    .get('/api/auth/oidc/callback', await route('../server/api/auth/oidc/callback.get'))
    .get('/api/auth/oidc/logout', await route('../server/api/auth/oidc/logout.get'))
    .get('/api/auth/session', await route('../server/api/auth/session.get'))
    .post('/api/auth/login', await route('../server/api/auth/login.post'))
    .post('/api/auth/logout', await route('../server/api/auth/logout.post'))
    .get('/api/bff/**', await route('../server/api/bff/[...path]'))
  handle = toWebHandler(createApp().use(router))
})

afterAll(() => idp.close())

beforeEach(() => {
  idp.state.apiStatus = 200
  idp.state.nonceOverride = ''
  idp.state.sessionStatus = null
  idp.state.retryAfter = null
  idp.state.records.length = 0
  Object.assign(idp.state, { authAge: 0, forgedSignature: false, idTokenPadding: 0 })
  idp.state.revokeStatuses.length = 0
  idp.state.revocations.length = 0
  idp.state.brokenRecord = null
  Object.assign(config.oidc, { roleClaim: 'role', tenantIdClaim: 'tenantId', consumerIdClaim: 'consumerId' })
})

/** 最小的 cookie jar：照 Set-Cookie 增刪。 */
function browser() {
  const jar = new Map<string, string>()
  return {
    jar,
    async request(path: string, init: RequestInit = {}) {
      const cookie = [...jar].map(([name, value]) => `${name}=${value}`).join('; ')
      const response = await handle(new Request(`http://test${path}`, {
        ...init, headers: { ...init.headers as Record<string, string>, cookie },
      }))
      for (const header of response.headers.getSetCookie()) {
        const [pair] = header.split(';') as [string]
        const name = pair.slice(0, pair.indexOf('='))
        const value = pair.slice(pair.indexOf('=') + 1)
        if (!value || /Max-Age=0\b/i.test(header)) jar.delete(name)
        else jar.set(name, value)
      }
      return response
    },
  }
}

type Browser = ReturnType<typeof browser>

async function start(client: Browser, returnTo?: string) {
  const query = returnTo === undefined ? '' : `?returnTo=${encodeURIComponent(returnTo)}`
  const response = await client.request(`/api/auth/oidc/login${query}`, { headers: { host: 'evil.example.test' } })
  expect(response.status).toBe(302)
  return { response, url: new URL(response.headers.get('location')!) }
}

async function finish(client: Browser, search: string) {
  const response = await client.request(`/api/auth/oidc/callback${search}`)
  expect(response.status).toBe(302)
  return { response, location: response.headers.get('location')! }
}

async function login(claims: Record<string, unknown> = {}, client = browser()) {
  const { url } = await start(client)
  const granted = idp.authorize(url, claims)
  return { client, ...granted, ...await finish(client, granted.search) }
}

const user = async (client: Browser) =>
  (await (await client.request('/api/auth/session')).json() as { user: Record<string, unknown> | null, loginMode: string })

describe('授權碼＋PKCE', () => {
  it('導向 IdP 時帶 state、nonce、S256 challenge，redirect_uri 不從 Host 推導', async () => {
    const client = browser()
    const { url, response } = await start(client)

    expect(url.origin).toBe(idp.state.issuer)
    expect(Object.fromEntries(url.searchParams)).toMatchObject({
      client_id: CLIENT_ID,
      response_type: 'code',
      scope: 'openid profile',
      redirect_uri: `${APP}/api/auth/oidc/callback`,
      code_challenge_method: 'S256',
    })
    for (const name of ['state', 'nonce', 'code_challenge']) expect(url.searchParams.get(name)).toBeTruthy()

    const [cookie] = response.headers.getSetCookie()
    expect(cookie).toContain('HttpOnly')
    expect(cookie).toContain('SameSite=Lax')
    expect(cookie).toContain('Path=/api/auth/oidc')
    // 加密保存：state 與 nonce 不以明文出現。
    expect(cookie).not.toContain(url.searchParams.get('state'))
    expect(cookie).not.toContain(url.searchParams.get('nonce'))
  })

  it('secure 模式的交易與登出 cookie 用 __Host- 前綴且 Path=/', async () => {
    config.cookieSecure = true
    try {
      const client = browser()
      const [transaction] = (await start(client)).response.headers.getSetCookie()
      expect(transaction).toMatch(/^__Host-apikm_oidc=.*Path=\/;/)

      await login({}, client)
      await client.request('/api/auth/logout', { method: 'POST' })
      expect([...client.jar.keys()]).toEqual(['__Host-apikm_logout'])
    }
    finally {
      config.cookieSecure = false
    }
  })

  it('完成後建立工作階段、回到原頁，回應不帶 token', async () => {
    const client = browser()
    const { url } = await start(client, '/keys?status=Active')
    const granted = idp.authorize(url, { name: '王小明' })
    const { location, response } = await finish(client, granted.search)

    expect(location).toBe('/keys?status=Active')
    expect([...client.jar.keys()]).toEqual(['apikm_session'])
    for (const part of granted.accessToken.split('.')) {
      expect(response.headers.getSetCookie().join()).not.toContain(part)
    }
    const session = await user(client)
    expect(session).toMatchObject({ loginMode: 'oidc', user: { name: '王小明', role: 'TenantAdmin' } })
    expect(JSON.stringify(session)).not.toContain(granted.accessToken.split('.')[1])
  })

  it('站外的返回路徑改回首頁', async () => {
    const client = browser()
    const { url } = await start(client, '//evil.example.test/x')

    expect((await finish(client, idp.authorize(url).search)).location).toBe('/')
  })

  it('state 不符時不換 token', async () => {
    const client = browser()
    const { url } = await start(client)
    const { code } = idp.authorize(url)
    const before = idp.state.tokenRequests

    const { location } = await finish(client, `?code=${code}&state=forged`)

    expect(location).toBe('/login?error=failed')
    expect(idp.state.tokenRequests).toBe(before)
    expect((await user(client)).user).toBeNull()
  })

  it('沒有交易 cookie（別人的 callback 網址）不接受', async () => {
    const { url } = await start(browser())
    const victim = browser()
    const before = idp.state.tokenRequests

    expect((await finish(victim, idp.authorize(url).search)).location).toBe('/login?error=expired')
    expect(idp.state.tokenRequests).toBe(before)
    expect(victim.jar.size).toBe(0)
  })

  it('同一個 callback 不能重放', async () => {
    const client = browser()
    const { url } = await start(client)
    const { search } = idp.authorize(url)
    const [name, value] = [...client.jar][0]!
    await finish(client, search)
    await client.request('/api/auth/logout', { method: 'POST' })
    client.jar.clear()

    expect((await finish(client, search)).location).toBe('/login?error=expired')
    // 即使交易 cookie 也被抄走，IdP 的一次性 code 仍擋下。
    client.jar.set(name, value)
    expect((await finish(client, search)).location).toBe('/login?error=failed')
    expect((await user(client)).user).toBeNull()
  })

  it('IdP 回錯誤時不反射它的內容', async () => {
    const client = browser()
    const { url } = await start(client)
    const state = url.searchParams.get('state')!

    const { location } = await finish(client, `?error=access_denied&error_description=<script>&state=${state}`)

    expect(location).toBe('/login?error=failed')
    expect((await user(client)).user).toBeNull()
  })

  it('ID token 的 nonce 不符時拒絕', async () => {
    idp.state.nonceOverride = 'forged-nonce'
    const { location, client } = await login()

    expect(location).toBe('/login?error=failed')
    expect((await user(client)).user).toBeNull()
  })

  it('權杖已被強制登出時說明原因，不建立工作階段', async () => {
    const client = browser()
    const { url } = await start(client)
    const granted = idp.authorize(url)
    idp.state.revoked.add(granted.accessToken)

    expect((await finish(client, granted.search)).location).toBe('/login?error=revoked')
    expect((await user(client)).user).toBeNull()
  })

  it('API 不接受 token 時不建立工作階段', async () => {
    idp.state.apiStatus = 401
    const { location, client } = await login()

    expect(location).toBe('/login?error=failed')
    expect((await user(client)).user).toBeNull()
  })

  it.each([
    ['System', 'System'],
    ['人員與系統帳號的角色並存', ['PlatformAdmin', 'KeyValidator']],
    ['沒有角色', undefined],
    ['未知角色', 'Auditor'],
    ['兩個角色', ['TenantAdmin', 'PlatformAdmin']],
  ])('%s 不能登入介面', async (_, role) => {
    const { location, client } = await login({ role })

    expect(location).toBe('/login?error=role')
    expect((await user(client)).user).toBeNull()
  })

  it('多值角色只認得一個時採用它', async () => {
    const { client } = await login({ role: ['offline_access', 'SecurityAdmin'] })

    expect((await user(client)).user).toMatchObject({ role: 'SecurityAdmin' })
  })

  it('claim 名稱可對應，預設名稱不再生效', async () => {
    Object.assign(config.oidc, { roleClaim: 'https://example.test/role', tenantIdClaim: 'org_id' })
    const { client } = await login({
      'https://example.test/role': 'Consumer', org_id: 'mapped', role: 'PlatformAdmin', tenantId: 'ignored',
    })

    expect((await user(client)).user).toMatchObject({ role: 'Consumer', tenantId: 'mapped' })
  })

  it('多個 tenantId 時拒絕', async () => {
    const { location } = await login({ tenantId: ['a', 'b'] })

    expect(location).toBe('/login?error=failed')
  })

  it('大的 token 分段存放，改成小的之後清掉多餘分段', async () => {
    const big = await login({ groups: 'g'.repeat(3000) })
    const chunks = [...big.client.jar]

    expect(chunks.length).toBeGreaterThan(1)
    for (const [name, value] of chunks) expect(name.length + value.length).toBeLessThan(4000)
    expect((await user(big.client)).user).not.toBeNull()

    await login({}, big.client)
    expect([...big.client.jar.keys()]).toEqual(['apikm_session'])
    expect((await user(big.client)).user).not.toBeNull()
  })
})

describe('ID token 與 client 認證', () => {
  // metadata 只在探索時讀一次；換設定強迫重新探索。
  const rediscover = async (authMethods: string[] | undefined) => {
    idp.state.authMethods = authMethods
    config.oidc.clientSecret = 'rediscover'
    await browser().request('/api/auth/oidc/login')
    config.oidc.clientSecret = CLIENT_SECRET
  }

  it('ID token 不是用 IdP 的金鑰簽的就拒絕', async () => {
    idp.state.forgedSignature = true
    const { location, client } = await login()

    expect(location).toBe('/login?error=failed')
    expect((await user(client)).user).toBeNull()
  })

  it('要求 IdP 依 max_age 重新驗證', async () => {
    const { url } = await start(browser())

    expect(url.searchParams.get('max_age')).toBe('43200')
  })

  it.each([
    ['沒有 auth_time', null, 'auth_time'],
    ['IdP 沒有照 max_age 重新驗證', 43200 + 120, 'stale'],
  ])('%s 時拒絕登入並說明原因，仍可登出 IdP', async (_, authAge, error) => {
    idp.state.authAge = authAge
    const { location, client } = await login()

    expect(location).toBe(`/login?error=${error}`)
    expect((await user(client)).user).toBeNull()
    expect([...client.jar.keys()]).toEqual(['apikm_logout'])
    expect(idp.state.records).toEqual([{ token: null, failure: 'idp' }])
  })

  it('auth_time 在期限內就接受', async () => {
    idp.state.authAge = 43000

    expect((await login()).location).toBe('/')
  })

  it.each([
    ['未宣告', undefined, 'client_secret_basic'],
    ['兩者都支援', ['client_secret_post', 'client_secret_basic'], 'client_secret_basic'],
    ['只支援 post', ['client_secret_post'], 'client_secret_post'],
  ])('IdP %s（%j）時用 %s', async (_, methods, expected) => {
    await rediscover(methods)
    idp.state.clientAuth.length = 0

    expect((await login()).location).toBe('/')
    expect(idp.state.clientAuth).toEqual([expected])
  })
})

describe('ID token 的簽章演算法（ADR-055 §4）', () => {
  async function loginAgainst(algorithm: SigningAlgorithm) {
    const standard = idp
    idp = await startFakeIdp({ algorithm })
    config.apiBaseUrl = config.oidc.issuer = idp.state.issuer
    try {
      const { client, location } = await login()
      return { client, location, user: (await user(client)).user, records: idp.state.records }
    }
    finally {
      await idp.close()
      idp = standard
      config.apiBaseUrl = config.oidc.issuer = idp.state.issuer
    }
  }

  it('IdP 宣告並使用 ES256 也拒絕，不建立工作階段，日誌只記原因', async () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    try {
      const result = await loginAgainst('ES256')

      expect(result.location).toBe('/login?error=failed')
      expect(result.user).toBeNull()
      expect(result.client.jar.size).toBe(0)
      expect(result.records).toEqual([{ token: null, failure: 'idp' }])
      expect(warn.mock.calls).toEqual([['[oidc] code exchange failed: ID_TOKEN_ES256_NOT_ACCEPTED']])
    }
    finally {
      warn.mockRestore()
    }
  })

  it.each(['RS256', 'ES384'] as const)('%s 可以登入', async (algorithm) => {
    const result = await loginAgainst(algorithm)

    expect(result.location).toBe('/')
    expect(result.user).not.toBeNull()
  })
})

describe('跨站發起的登入', () => {
  const visit = (site?: string) => browser().request('/api/auth/oidc/login?returnTo=/keys', {
    headers: site ? { 'sec-fetch-site': site } : {},
  })

  it('cross-site 不開始登入，導回登入頁', async () => {
    const response = await visit('cross-site')

    expect(response.headers.get('location')).toBe('/login')
    expect(response.headers.getSetCookie()).toEqual([])
  })

  it.each(['same-origin', 'same-site', 'none', undefined])('Sec-Fetch-Site %s 照常開始', async (site) => {
    const response = await visit(site)

    expect(new URL(response.headers.get('location')!).origin).toBe(idp.state.issuer)
  })
})

describe('工作階段放不下', () => {
  it('導回登入頁說明原因，不建立工作階段，仍可登出 IdP', async () => {
    const { client, location, accessToken } = await login({ groups: 'g'.repeat(4500) })

    expect(accessToken.length).toBeGreaterThan(5500)
    expect(location).toBe('/login?error=size')
    expect((await user(client)).user).toBeNull()
    expect([...client.jar.keys()]).toEqual(['apikm_logout'])
  })

  it('之後登入成功會清掉登出提示，不讓它跟工作階段一起佔標頭', async () => {
    const { client } = await login({ role: 'System' })
    expect([...client.jar.keys()]).toEqual(['apikm_logout'])

    await login({}, client)

    expect([...client.jar.keys()]).toEqual(['apikm_session'])
  })
})

describe('OIDC 模式的登入與登出', () => {
  it('停用貼 token 登入', async () => {
    const response = await browser().request('/api/auth/login', {
      method: 'POST', body: JSON.stringify({ token: fakeToken() }), headers: { 'content-type': 'application/json' },
    })

    expect(response.status).toBe(404)
    expect(response.headers.getSetCookie()).toEqual([])
  })

  it('登出清掉工作階段並導向 IdP 的 end-session', async () => {
    const { client, accessToken } = await login()

    const posted = await client.request('/api/auth/logout', { method: 'POST' })
    const body = await posted.text()
    expect(JSON.parse(body)).toEqual({ ok: true, next: '/api/auth/oidc/logout' })
    expect((await user(client)).user).toBeNull()

    const redirect = await client.request('/api/auth/oidc/logout')
    const url = new URL(redirect.headers.get('location')!)
    expect(url.pathname).toBe('/logout')
    expect(url.searchParams.get('post_logout_redirect_uri')).toBe(`${APP}/login`)
    expect(url.searchParams.get('id_token_hint')).toBeTruthy()
    expect(url.href).not.toContain(accessToken)
    expect(client.jar.size).toBe(0)
  })

  it('id_token 太大而沒存下時，仍作廢權杖並導向 end-session，改帶 client_id', async () => {
    idp.state.idTokenPadding = 6000
    const { client, accessToken } = await login()
    expect((await user(client)).user).not.toBeNull()

    await client.request('/api/auth/logout', { method: 'POST' })
    expect(idp.state.revocations).toEqual([accessToken])

    const url = new URL((await client.request('/api/auth/oidc/logout')).headers.get('location')!)
    expect(url.pathname).toBe('/logout')
    expect(Object.fromEntries(url.searchParams)).toEqual({
      client_id: CLIENT_ID, post_logout_redirect_uri: `${APP}/login`,
    })
    expect(client.jar.size).toBe(0)
  })

  it('IdP 沒有登出端點時，回登入頁並告知 IdP 可能還登入著', async () => {
    const standard = idp
    idp = await startFakeIdp({ endSession: false })
    config.apiBaseUrl = config.oidc.issuer = idp.state.issuer
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    try {
      const { client } = await login()
      await client.request('/api/auth/logout', { method: 'POST' })

      const response = await client.request('/api/auth/oidc/logout')

      expect(response.headers.get('location')).toBe('/login?error=idp_session')
      expect((await user(client)).user).toBeNull()
      expect(client.jar.size).toBe(0)
      expect(warn).toHaveBeenCalledOnce()
    }
    finally {
      warn.mockRestore()
      await idp.close()
      idp = standard
      config.apiBaseUrl = config.oidc.issuer = idp.state.issuer
    }
  })

  it('沒經過登出請求的 GET 不會結束 IdP 工作階段', async () => {
    const { client } = await login()

    const response = await client.request('/api/auth/oidc/logout')

    expect(response.headers.get('location')).toBe('/login')
    expect((await user(client)).user).not.toBeNull()
  })

  it('沒設定 issuer 時沒有 OIDC 端點', async () => {
    const issuer = config.oidc.issuer
    config.oidc.issuer = ''
    try {
      expect((await browser().request('/api/auth/oidc/login')).status).toBe(404)
      expect((await browser().request('/api/auth/oidc/callback?code=x&state=y')).status).toBe(404)
      expect(await user(browser())).toEqual({ user: null, loginMode: 'token' })
    }
    finally {
      config.oidc.issuer = issuer
    }
  })
})

describe('登入紀錄', () => {
  const issuer = () => idp.state.issuer
  const paste = async (token: string, client = browser()) => {
    config.oidc.issuer = ''
    try {
      const response = await client.request('/api/auth/login', {
        method: 'POST', body: JSON.stringify({ token }), headers: { 'content-type': 'application/json' },
      })
      return { client, status: response.status, retryAfter: response.headers.get('retry-after'), body: await response.json() as { data?: { errorCode: string } } }
    }
    finally {
      config.oidc.issuer = issuer()
    }
  }

  it('貼 token 成功時以該 token 記錄', async () => {
    const token = fakeToken()
    const { status, client } = await paste(token)

    expect(status).toBe(200)
    expect(client.jar.has('apikm_session')).toBe(true)
    expect(idp.state.records).toEqual([{ token, failure: null }])
  })

  it('API 不接受就不建立工作階段', async () => {
    idp.state.apiStatus = 401
    const { status, client } = await paste(fakeToken())

    expect(status).toBe(401)
    expect(client.jar.size).toBe(0)
    expect(idp.state.records).toHaveLength(1)
  })

  it.each([404, 500])('記錄端點回 %i 時仍以唯讀端點確認 token', async (sessionStatus) => {
    idp.state.sessionStatus = sessionStatus
    expect((await paste(fakeToken())).status).toBe(200)

    idp.state.apiStatus = 401
    const rejected = await paste(fakeToken())
    expect(rejected.status).toBe(401)
    expect(rejected.client.jar.size).toBe(0)

    idp.state.apiStatus = 500
    const unknown = await paste(fakeToken())
    expect(unknown.status).toBe(502)
    expect(unknown.client.jar.size).toBe(0)
  })

  it('記錄端點限速時不改走唯讀端點：不能有沒留紀錄的登入', async () => {
    idp.state.sessionStatus = 429
    idp.state.retryAfter = '3'
    const { status, retryAfter, client } = await paste(fakeToken())

    expect(status).toBe(429)
    expect(retryAfter).toBe('3')
    expect(client.jar.has('apikm_session')).toBe(false)
  })

  it('API 限速時回 429 與 Retry-After，不說成 token 錯誤、不建立工作階段', async () => {
    idp.state.apiStatus = 429
    idp.state.retryAfter = '12'
    const { status, body, retryAfter, client } = await paste(fakeToken())

    expect(status).toBe(429)
    expect(body.data?.errorCode).toBe('RATE_LIMITED')
    expect(retryAfter).toBe('12')
    expect(client.jar.size).toBe(0)
  })

  it('OIDC 登入時 API 限速：導回登入頁帶等待秒數', async () => {
    idp.state.apiStatus = 429
    idp.state.retryAfter = '12'
    const { location, client } = await login()

    expect(location).toBe('/login?error=busy&retryAfter=12')
    expect((await user(client)).user).toBeNull()
  })

  it.each(['not-a-jwt', 'a.b.c'])('格式不合的 token %s 也送去讓 API 記錄', async (token) => {
    idp.state.apiStatus = 401
    const { status } = await paste(token)

    expect(status).toBe(401)
    // API 的判定可能比本站寬（時鐘容許值）：要標明已被拒，才不會記成登入成功。
    expect(idp.state.records).toEqual([{ token, failure: 'rejected' }])
  })

  it.each(['abc\r\nX-Injected: 1', 'abc def', '中文'])('不能放進標頭的內容 %j 不送出', async (token) => {
    expect((await paste(token)).status).toBe(401)
    expect(idp.state.records).toEqual([{ token: null, failure: 'rejected' }])
  })

  it('超過貼上上限的不送 token，記為 size', async () => {
    const { status } = await paste(fakeToken({ groups: 'g'.repeat(3000) }))

    expect(status).toBe(401)
    expect(idp.state.records).toEqual([{ token: null, failure: 'size' }])
  })

  it('記錄呼叫失敗不改變拒絕結果', async () => {
    idp.state.sessionStatus = 500
    const { status, body } = await paste('not-a-jwt')

    expect(status).toBe(401)
    expect(body.data?.errorCode).toBe('INVALID_TOKEN')
  })

  it('OIDC 成功時以 access token 記錄', async () => {
    const { accessToken } = await login()

    expect(idp.state.records).toEqual([{ token: accessToken, failure: null }])
  })

  it('沒有交易 cookie 記為 expired', async () => {
    const { url } = await start(browser())
    await finish(browser(), idp.authorize(url).search)

    expect(idp.state.records).toEqual([{ token: null, failure: 'expired' }])
  })

  it.each([
    ['state', '?code=x&state=forged'],
    ['idp', '?error=access_denied&state=STATE'],
  ])('換不到 token 記為 %s', async (failure, search) => {
    const client = browser()
    const { url } = await start(client)
    await finish(client, search.replace('STATE', url.searchParams.get('state')!))

    expect(idp.state.records).toEqual([{ token: null, failure }])
  })

  it('角色不能用記為 role', async () => {
    await login({ role: 'System' })

    expect(idp.state.records).toEqual([{ token: null, failure: 'role' }])
  })

  it('工作階段放不下只記 size，不記成功', async () => {
    await login({ groups: 'g'.repeat(4500) })

    expect(idp.state.records).toEqual([{ token: null, failure: 'size' }])
  })

  it('access token 宣告不合時送去讓 API 記錄', async () => {
    idp.state.apiStatus = 401
    const { accessToken } = await login({ tenantId: ['a', 'b'] })

    expect(idp.state.records).toEqual([{ token: accessToken, failure: 'rejected' }])
  })

  it('探索 IdP 失敗記為 idp', async () => {
    config.oidc.issuer = `${issuer().replace(/\/$/, '')}/missing`
    const real = idp.state.issuer
    try {
      expect((await browser().request('/api/auth/oidc/login')).headers.get('location')).toBe('/login?error=unavailable')
      expect(idp.state.records).toEqual([{ token: null, failure: 'idp' }])
    }
    finally {
      config.oidc.issuer = real
    }
  })
})

describe('登出作廢權杖', () => {
  const paste = (client: Browser, token: string) => client.request('/api/auth/login', {
    method: 'POST', body: JSON.stringify({ token }), headers: { 'content-type': 'application/json' },
  })
  const signIn = {
    token: async () => {
      config.oidc.issuer = ''
      const token = fakeToken()
      const client = browser()
      expect((await paste(client, token)).status).toBe(200)
      return { client, token }
    },
    oidc: async () => {
      const { client, accessToken } = await login()
      return { client, token: accessToken }
    },
  }
  const issuer = () => idp.state.issuer
  afterEach(() => {
    config.oidc.issuer = issuer()
    config.apiBaseUrl = issuer()
    vi.restoreAllMocks()
  })

  const logout = async (client: Browser) => {
    const response = await client.request('/api/auth/logout', { method: 'POST' })
    expect(response.status).toBe(200)
    return await response.json() as { ok: boolean, next?: string, revoked?: boolean }
  }
  const copy = (client: Browser) => {
    const stolen = browser()
    for (const [name, value] of client.jar) stolen.jar.set(name, value)
    return stolen
  }

  describe.each(['token', 'oidc'] as const)('%s 模式', (mode) => {
    it('作廢目前的權杖，先前複製的 cookie 不能再用', async () => {
      const { client, token } = await signIn[mode]()
      const stolen = copy(client)
      expect((await stolen.request('/api/bff/scopes')).status).toBe(200)

      const body = await logout(client)

      expect(body).not.toHaveProperty('revoked')
      expect(idp.state.revocations).toEqual([token])
      expect(client.jar.has('apikm_session')).toBe(false)
      const refused = await stolen.request('/api/bff/scopes')
      expect(refused.status).toBe(401)
      expect(await refused.json()).toMatchObject({ errorCode: 'TOKEN_REVOKED' })
      expect(stolen.jar.size).toBe(0)
    })

    it('作廢失敗仍完成登出並回 revoked: false，日誌不帶權杖', async () => {
      const { client, token } = await signIn[mode]()
      const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
      idp.state.revokeStatuses.push(500, 429)

      const body = await logout(client)

      expect(body).toMatchObject({ ok: true, revoked: false })
      expect(idp.state.revocations).toEqual([token, token])
      expect(client.jar.has('apikm_session')).toBe(false)
      expect(warn.mock.calls).toEqual([['[logout] revoke failed: 429']])
    })
  })

  it('權杖先前已作廢，視為成功且不重試', async () => {
    const { client, token } = await signIn.token()
    idp.state.revoked.add(token)

    expect(await logout(client)).toEqual({ ok: true })
  })

  // 例如 IdP 剛換金鑰而這個副本還沒更新：權杖在別的副本仍然有效。
  it('其他原因的 401 不算作廢：重試一次，仍不行就提示', async () => {
    const { client, token } = await signIn.token()
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    idp.state.revokeStatuses.push(401, 401)

    expect(await logout(client)).toEqual({ ok: true, revoked: false })
    expect(idp.state.revocations).toEqual([token, token])
    expect(warn.mock.calls).toEqual([['[logout] revoke failed: 401']])
    expect(client.jar.size).toBe(0)
  })

  it('本機時鐘認為剛到期的權杖也送去作廢：API 有容許值，可能還接受它', async () => {
    config.oidc.issuer = ''
    const client = browser()
    const token = fakeToken({ exp: Math.floor(Date.now() / 1000) + 30 })
    expect((await paste(client, token)).status).toBe(200)
    vi.useFakeTimers({ now: Date.now() + 40_000, toFake: ['Date'] })
    try {
      expect(await logout(client)).toEqual({ ok: true })
    }
    finally {
      vi.useRealTimers()
    }
    expect(idp.state.revocations).toEqual([token])
  })

  it('第一次失敗、重試成功時不提示', async () => {
    const { client } = await signIn.token()
    idp.state.revokeStatuses.push(503)

    expect(await logout(client)).toEqual({ ok: true })
    expect(idp.state.revocations).toHaveLength(2)
  })

  it('API 一直不回應時逾時放棄，不卡住登出', async () => {
    const { client } = await signIn.token()
    const timeout = AbortSignal.timeout.bind(AbortSignal)
    const spy = vi.spyOn(AbortSignal, 'timeout').mockImplementation(() => timeout(50))
    vi.spyOn(console, 'warn').mockImplementation(() => {})
    idp.state.revokeStatuses.push('hang', 'hang')

    expect(await logout(client)).toEqual({ ok: true, revoked: false })
    expect(spy.mock.calls).toEqual([[5000], [5000]])
    expect(client.jar.size).toBe(0)
  })

  it('連不上 API 仍完成登出', async () => {
    const { client } = await signIn.token()
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    config.apiBaseUrl = 'http://127.0.0.1:1'

    expect(await logout(client)).toEqual({ ok: true, revoked: false })
    expect(warn.mock.calls).toEqual([['[logout] revoke failed: unreachable']])
    expect(client.jar.size).toBe(0)
  })

  it('沒有工作階段時不呼叫 API', async () => {
    config.oidc.issuer = ''

    expect(await logout(browser())).toEqual({ ok: true })
    expect(idp.state.revocations).toEqual([])
  })

  it.each([
    ['登入紀錄端點', null],
    ['紀錄端點故障時的唯讀端點', 500],
  ])('貼上已登出的 token：%s回 TOKEN_REVOKED，不建立工作階段', async (_, broken) => {
    const { client, token } = await signIn.token()
    await logout(client)
    idp.state.brokenRecord = broken

    const response = await paste(client, token)

    expect(response.status).toBe(401)
    expect(await response.json()).toMatchObject({ data: { errorCode: 'TOKEN_REVOKED' } })
    expect(client.jar.size).toBe(0)
  })
})

describe('返回路徑', () => {
  it.each(['/', '/keys', '/keys/abc?tab=policy#x'])('接受站內路徑 %s', (path) => {
    expect(safeReturnPath(path)).toBe(path)
  })

  it.each([
    undefined, ['/keys'], '', 'keys', 'https://evil.example.test', '//evil.example.test', '/\\evil.example.test',
    '/..//evil.example.test', '/\t/evil.example.test', 'javascript:alert(1)', '/api/auth/oidc/logout', '/login', `/${'a'.repeat(600)}`,
  ])('拒絕 %j', (path) => {
    expect(safeReturnPath(path)).toBe('/')
  })
})

describe('啟動設定', () => {
  const valid = {
    cookieSecure: true,
    appOrigin: 'https://admin.example.test',
    oidc: { issuer: 'https://idp.example.test/realms/x', clientId: 'web', clientSecret: 'fake-secret', maxAgeSeconds: 43200 },
  }
  const problems = (change: Record<string, unknown> = {}, oidc: Record<string, unknown> = {}) =>
    oidcProblems({ ...valid, ...change, oidc: { ...valid.oidc, ...oidc } })

  it('完整設定或完全沒設定都可以', () => {
    expect(problems()).toEqual([])
    expect(oidcProblems({ cookieSecure: true, appOrigin: '', oidc: { issuer: '', clientId: '', clientSecret: '' } })).toEqual([])
  })

  it.each([
    ['NUXT_OIDC_ISSUER', {}, { issuer: 'http://idp.example.test' }],
    ['NUXT_OIDC_ISSUER', {}, { issuer: 'idp.example.test' }],
    ['NUXT_OIDC_ISSUER', {}, { issuer: '' }],
    ['NUXT_OIDC_CLIENT_ID', {}, { clientId: '' }],
    ['NUXT_OIDC_CLIENT_SECRET', {}, { clientSecret: '' }],
    ['NUXT_APP_ORIGIN', { appOrigin: '' }, {}],
    ['NUXT_APP_ORIGIN', { appOrigin: 'https://admin.example.test/path' }, {}],
  ])('指出 %s', (name, change, oidc) => {
    expect(problems(change, oidc).join()).toContain(name)
    expect(problems(change, oidc).join()).not.toContain('fake-secret')
  })

  it.each([899, 86401, 900.5, 'abc', ''])('NUXT_OIDC_MAX_AGE_SECONDS=%j 超出範圍', (maxAgeSeconds) => {
    expect(problems({}, { maxAgeSeconds }).join()).toContain('NUXT_OIDC_MAX_AGE_SECONDS')
  })

  it.each([900, '86400'])('NUXT_OIDC_MAX_AGE_SECONDS=%j 可以', (maxAgeSeconds) => {
    expect(problems({}, { maxAgeSeconds })).toEqual([])
  })

  it('純 HTTP 的本機測試（NUXT_COOKIE_SECURE=false）才接受 http issuer', () => {
    expect(problems({ cookieSecure: 'false' }, { issuer: 'http://idp.localhost:8081' })).toEqual([])
  })
})
