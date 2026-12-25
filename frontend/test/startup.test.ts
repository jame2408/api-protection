import { describe, expect, it, vi } from 'vitest'
import { jsonConsole } from '../server/utils/json-console'
import { transportCheck } from '../server/utils/transport-config'

describe('傳輸設定檢查', () => {
  const valid = { apiBaseUrl: 'https://api.example.test', cookieSecure: true, appOrigin: 'https://admin.example.test' }
  const check = (change: Record<string, unknown> = {}) => transportCheck({ ...valid, ...change })

  it.each([
    {},
    { appOrigin: '' },
    { appOrigin: 'http://localhost:3000' },
    { apiBaseUrl: 'http://127.0.0.1:8080' },
    { apiBaseUrl: 'http://api.localhost:8080' },
    { apiBaseUrl: 'http://[::1]:8080' },
  ])('%j 沒有問題也沒有警告', (change) => {
    expect(check(change)).toEqual({ problems: [], warnings: [] })
  })

  it.each([
    ['NUXT_API_BASE_URL', { apiBaseUrl: 'http://apikeymgmt-api:8080' }],
    ['NUXT_COOKIE_SECURE', { cookieSecure: 'false' }],
    ['NUXT_COOKIE_SECURE', { cookieSecure: false }],
  ])('警告 %s', (name, change) => {
    expect(check(change)).toEqual({ problems: [], warnings: [expect.stringContaining(name)] })
  })

  it.each([true, 'true'])('確認叢集內已加密（%j）就不警告 API 的 http', (internalTrafficEncrypted) => {
    expect(check({ apiBaseUrl: 'http://apikeymgmt-api:8080', internalTrafficEncrypted }).warnings).toEqual([])
  })

  it('只有 true 才算確認', () => {
    expect(check({ apiBaseUrl: 'http://apikeymgmt-api:8080', internalTrafficEncrypted: 'yes' }).warnings).toHaveLength(1)
  })

  it('cookie 為 secure 而 origin 是 http 時拒絕啟動', () => {
    expect(check({ appOrigin: 'http://admin.example.test' }).problems).toEqual([expect.stringContaining('NUXT_APP_ORIGIN')])
    expect(check({ appOrigin: 'http://admin.example.test', cookieSecure: 'false' }).problems).toEqual([])
  })
})

describe('日誌', () => {
  it('一行一筆 JSON，帶 UTC 時間，換行不能假造紀錄', () => {
    vi.useFakeTimers({ now: new Date('2026-12-25T01:02:03.004Z') })
    const lines: string[] = []
    const write = (line: unknown) => void lines.push(String(line))
    const target = { log: write, info: write, warn: write, error: write, debug: write }
    jsonConsole(target)

    target.warn('[oidc] %s failed\n{"level":"info"}', 'discovery')
    target.error('boom', new Error('x'))
    vi.useRealTimers()

    expect(lines).toHaveLength(2)
    for (const line of lines) expect(line).not.toContain('\n')
    expect(JSON.parse(lines[0]!)).toEqual({
      time: '2026-12-25T01:02:03.004Z', level: 'warn', message: '[oidc] discovery failed\n{"level":"info"}',
    })
    expect(JSON.parse(lines[1]!)).toMatchObject({ level: 'error', message: expect.stringContaining('Error: x') })
  })
})
