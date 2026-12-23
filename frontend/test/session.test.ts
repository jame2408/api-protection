import { createApp, eventHandler, toWebHandler } from 'h3'
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { endSession, readSession, SESSION_COOKIE, startSession } from '../server/utils/session'
import { MAX_SESSION_SECONDS, readToken, sessionLifetime } from '../server/utils/token'
import { fakeToken } from './fake-token'

const NAME = `__Host-${SESSION_COOKIE}`
const config = { sessionPassword: 'fake-session-password-for-tests-only-0000', cookieSecure: true }

let handle: (request: Request) => Promise<Response>

beforeAll(() => {
  vi.stubGlobal('useRuntimeConfig', () => config)
  const app = createApp()
  app.use('/login', eventHandler(async (event) => {
    const token = event.headers.get('x-test-token')!
    const result = readToken(token, Date.now() / 1000)
    if (!result.ok) return { ok: false }
    await startSession(event, token, result.user)
    return { ok: true }
  }))
  app.use('/read', eventHandler(async event => ({ session: await readSession(event) })))
  app.use('/logout', eventHandler(async (event) => {
    await endSession(event)
    return {}
  }))
  handle = toWebHandler(app)
})

afterEach(() => vi.useRealTimers())

async function login(token: string, cookie = '') {
  const response = await handle(new Request('http://test/login', { headers: { 'x-test-token': token, cookie } }))
  return response.headers.getSetCookie().find(c => c.startsWith(`${NAME}=`))!
}

async function read(cookie: string) {
  const response = await handle(new Request('http://test/read', { headers: { cookie: cookie.split(';')[0]! } }))
  return { body: await response.json() as { session: { token: string } | null }, response }
}

describe('工作階段 cookie', () => {
  it('是 httpOnly、Secure、SameSite=Strict，且內容看不到 token', async () => {
    const token = fakeToken()
    const cookie = await login(token)

    expect(cookie).toContain('HttpOnly')
    expect(cookie).toContain('Secure')
    expect(cookie).toContain('SameSite=Strict')
    expect(cookie).toContain('Path=/;')
    for (const part of token.split('.')) expect(cookie).not.toContain(part)
    expect((await read(cookie)).body.session?.token).toBe(token)
  })

  it('效期不超過 token 的 exp', async () => {
    const cookie = await login(fakeToken({ exp: Math.floor(Date.now() / 1000) + 120 }))
    const maxAge = Number(/Max-Age=(\d+)/.exec(cookie)![1])

    expect(maxAge).toBeLessThanOrEqual(120)
    expect(sessionLifetime(10 ** 10, 0)).toBe(MAX_SESSION_SECONDS)
  })

  it('token 到期後視同未登入', async () => {
    const cookie = await login(fakeToken({ exp: Math.floor(Date.now() / 1000) + 60 }))
    vi.useFakeTimers({ now: Date.now() + 61_000, toFake: ['Date'] })

    expect((await read(cookie)).body.session).toBeNull()
  })

  it('重新登入以新的 token 與效期取代舊工作階段', async () => {
    const first = await login(fakeToken({ sub: 'first', exp: Math.floor(Date.now() / 1000) + 60 }))
    const next = fakeToken({ sub: 'second' })
    const second = await login(next, first.split(';')[0])

    expect((await read(second)).body.session?.token).toBe(next)
    expect(Number(/Max-Age=(\d+)/.exec(second)![1])).toBeGreaterThan(60)
  })

  it('竄改的 cookie 無效；沒有 cookie 時不發新的', async () => {
    const cookie = await login(fakeToken())
    const [name, value] = cookie.split(';')[0]!.split('=') as [string, string]

    expect((await read(`${name}=${value.slice(0, -6)}AAAAAA`)).body.session).toBeNull()

    const anonymous = await handle(new Request('http://test/read'))
    expect(anonymous.headers.getSetCookie()).toEqual([])
  })

  it('secure 模式不讀沒有前綴的 cookie；非 secure 模式維持原名', async () => {
    const unprefixed = (await login(fakeToken())).replace('__Host-', '')
    expect((await read(unprefixed)).body.session).toBeNull()

    config.cookieSecure = false
    try {
      const response = await handle(new Request('http://test/login', { headers: { 'x-test-token': fakeToken() } }))
      const [plain] = response.headers.getSetCookie()
      expect(plain!.startsWith(`${SESSION_COOKIE}=`)).toBe(true)
      expect(plain).not.toContain('Secure')
    }
    finally {
      config.cookieSecure = true
    }
  })

  it('不接受以 header 帶入的工作階段', async () => {
    const cookie = await login(fakeToken())
    const sealed = cookie.split(';')[0]!.split('=')[1]!
    const response = await handle(new Request('http://test/read', { headers: { [`x-${SESSION_COOKIE}-session`]: sealed } }))

    expect(await response.json()).toEqual({ session: null })
  })
})

describe('token 宣告解析', () => {
  const now = Date.now() / 1000

  it.each([
    ['不是 JWT', 'fake'],
    ['已到期', fakeToken({ exp: Math.floor(now) - 1 })],
    ['沒有 exp', fakeToken({ exp: undefined })],
    ['沒有 sub', fakeToken({ sub: undefined })],
    ['太長', fakeToken({ name: 'x'.repeat(3000) })],
  ])('拒絕%s的 token', (_, token) => {
    expect(readToken(token, now)).toEqual({ ok: false, errorCode: 'INVALID_TOKEN' })
  })

  it('不讓 System 角色登入介面', () => {
    expect(readToken(fakeToken({ role: 'System' }), now)).toEqual({ ok: false, errorCode: 'UNSUPPORTED_ROLE' })
  })
})
