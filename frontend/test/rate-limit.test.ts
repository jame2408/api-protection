import { createServer } from 'node:http'
import type { AddressInfo } from 'node:net'
import { createApp, eventHandler, toWebHandler, type EventHandler } from 'h3'
import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest'
import { SECURITY_EVENT_REASONS, SECURITY_EVENT_TYPES } from '../app/utils/labels'
import { prepareSession } from '../server/utils/session'
import { errorMessage, toApiError } from '../shared/utils/errors'
import { checkSettings } from '../shared/utils/validation'
import { fakeToken } from './fake-token'

const failure = (status: number, retryAfter?: string) => toApiError({
  status,
  data: { errorCode: status === 429 ? 'RATE_LIMITED' : 'INTERNAL_ERROR' },
  response: new Response(null, { status, headers: retryAfter === undefined ? {} : { 'retry-after': retryAfter } }),
})
const message = (error: ReturnType<typeof toApiError>) => errorMessage(error.errorCode, error.status, error.retryAfter)

describe('429 的訊息', () => {
  it('有秒數時說出要等多久', () => {
    expect(message(failure(429, '12'))).toBe('請求太頻繁，請在 12 秒後再試。')
  })

  it.each([undefined, '', '0', '-1', '1.5', 'Wed, 21 Oct 2026 07:28:00 GMT', '<b>'])('秒數 %j 時用既有文字', (value) => {
    expect(message(failure(429, value))).toBe('請求太頻繁，請稍後再試。')
  })

  it('其他狀態不帶秒數', () => {
    expect(failure(503, '12').retryAfter).toBeUndefined()
  })
})

describe('管理 API 限速設定', () => {
  const valid = {
    maxGracePeriodDays: 7, securityEventRetentionDays: 90, auditRetentionDays: 1095,
    maxKeyValidityDaysProduction: 365, maxKeyValidityDaysSandbox: 365, keyExpiryNoticeDays: 30, unusedKeyNoticeDays: 90,
    managementRequestsPerMinute: 300, heavyOperationsPerMinute: 30, anonymousRequestsPerMinute: 60,
  }

  it.each([
    ['managementRequestsPerMinute', 60, 10000],
    ['heavyOperationsPerMinute', 5, 1000],
    ['anonymousRequestsPerMinute', 10, 10000],
  ] as const)('%s 接受 %i 到 %i 的整數', (name, min, max) => {
    for (const value of [min, max]) expect(checkSettings({ ...valid, [name]: value })).toBeNull()
    for (const value of [min - 1, max + 1, min + 0.5, '' as unknown as number]) {
      expect(checkSettings({ ...valid, [name]: value })).toContain(`${min} 到 ${max}`)
    }
  })

  it('安全事件有中文', () => {
    expect(SECURITY_EVENT_TYPES.RATE_LIMITED).toBeTruthy()
    for (const reason of ['user', 'heavy', 'anonymous']) expect(SECURITY_EVENT_REASONS[reason]).toBeTruthy()
  })
})

describe('BFF 轉送 Retry-After', () => {
  let status = 200
  const upstream = createServer((_, response) => {
    response.writeHead(status, { 'content-type': 'application/json', 'retry-after': '7' }).end('{}')
  })
  let handle: (request: Request) => Promise<Response>
  let cookie = ''

  beforeAll(async () => {
    await new Promise<void>(resolve => upstream.listen(0, '127.0.0.1', resolve))
    const config = {
      sessionPassword: 'fake-session-password-for-tests-only-0000',
      cookieSecure: false,
      apiBaseUrl: `http://127.0.0.1:${(upstream.address() as AddressInfo).port}`,
    }
    vi.stubGlobal('useRuntimeConfig', () => config)
    vi.stubGlobal('defineEventHandler', eventHandler)
    const bff = ((await import('../server/api/bff/[...path]')) as { default: EventHandler }).default
    const app = createApp()
    app.use('/login', eventHandler(async (event) => {
      const user = { sub: 's', name: 'n', role: 'PlatformAdmin' as const, tenantId: null, consumerId: null, exp: Date.now() / 1000 + 60 }
      const write = await prepareSession(event, fakeToken(), user)
      write?.()
      return {}
    }))
    app.use(bff)
    handle = toWebHandler(app)
    cookie = (await handle(new Request('http://test/login'))).headers.getSetCookie()[0]!.split(';')[0]!
  })

  afterAll(() => void upstream.close())

  it.each([[429, '7'], [503, '7'], [200, null], [500, null]])('上游回 %i 時 Retry-After 是 %j', async (code, expected) => {
    status = code
    const response = await handle(new Request('http://test/api/bff/admin/settings', { headers: { cookie } }))

    expect(response.status).toBe(code)
    expect(response.headers.get('retry-after')).toBe(expected)
    // 限速不是登入失效。
    expect(response.headers.getSetCookie()).toEqual([])
  })
})
