// 以真的 Node 伺服器打登入與 BFF：上限必須在讀完本文之前就生效。
import { createServer, request, type OutgoingHttpHeaders, type Server } from 'node:http'
import type { AddressInfo } from 'node:net'
import { createApp, createRouter, eventHandler, toNodeListener, toWebHandler, type App, type EventHandler } from 'h3'
import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest'
import { prepareSession } from '../server/utils/session'
import { readToken } from '../server/utils/token'
import { fakeToken } from './fake-token'

const LIMIT = 64 * 1024

let app: App
let server: Server
let port: number
let upstream: Server
let received: string[] = []
let sessionCookie: string

const config = {
  sessionPassword: 'fake-session-password-for-tests-only-0000',
  cookieSecure: false,
  apiBaseUrl: '',
  oidc: { issuer: '' },
}

const listen = (target: Server) => new Promise<number>(resolve =>
  target.listen(0, '127.0.0.1', () => resolve((target.address() as AddressInfo).port)))

beforeAll(async () => {
  upstream = createServer(async (incoming, response) => {
    let raw = ''
    for await (const chunk of incoming) raw += chunk
    received.push(raw)
    response.writeHead(200, { 'content-type': 'application/json' }).end('{}')
  })
  config.apiBaseUrl = `http://127.0.0.1:${await listen(upstream)}`
  vi.stubGlobal('useRuntimeConfig', () => config)
  vi.stubGlobal('defineEventHandler', eventHandler)

  const route = async (path: string) => ((await import(path)) as { default: EventHandler }).default
  const router = createRouter()
    .post('/api/auth/login', await route('../server/api/auth/login.post'))
    .use('/api/bff/**', await route('../server/api/bff/[...path]'))
    .get('/start', eventHandler(async (event) => {
      const token = fakeToken()
      const result = readToken(token, Date.now() / 1000)
      if (result.ok) (await prepareSession(event, token, result.user))?.()
      return {}
    }))
  app = createApp().use(router)
  server = createServer(toNodeListener(app))
  port = await listen(server)
  const [cookie] = (await toWebHandler(app)(new Request('http://test/start'))).headers.getSetCookie()
  sessionCookie = cookie!.split(';')[0]!
})

afterAll(() => {
  server.closeAllConnections()
  server.close()
  upstream.close()
})

/** chunks 之後不呼叫 end()：回得了應答就代表伺服器沒有等本文收完。 */
function send(path: string, headers: OutgoingHttpHeaders, chunks: string[], finish: boolean) {
  return new Promise<{ status: number, body: string }>((resolve, reject) => {
    const outgoing = request({ port, host: '127.0.0.1', method: 'POST', path, headers }, (response) => {
      let body = ''
      response.on('data', (chunk) => { body += chunk })
      response.on('end', () => {
        resolve({ status: response.statusCode!, body })
        outgoing.destroy()
      })
    })
    outgoing.on('error', reject)
    for (const chunk of chunks) outgoing.write(chunk)
    if (finish) outgoing.end()
    else outgoing.flushHeaders()
  })
}

const paths = ['/api/auth/login', '/api/bff/admin/tenants']
const headers = () => ({ 'content-type': 'application/json', 'cookie': sessionCookie })

describe.each(paths)('%s 的本文上限', (path) => {
  it('Content-Length 超限時一個位元組都不用讀就回 413', async () => {
    const response = await send(path, { ...headers(), 'content-length': LIMIT + 1 }, [], false)

    expect(response.status).toBe(413)
    expect(response.body).toContain('PAYLOAD_TOO_LARGE')
  }, 2000)

  it('沒有 Content-Length 時累計超限即中止', async () => {
    received = []
    const response = await send(path, headers(), ['x'.repeat(LIMIT), 'x'], false)

    expect(response.status).toBe(413)
    expect(received).toEqual([])
  }, 2000)

  it('web 串流超限同樣回 413', async () => {
    const response = await toWebHandler(app)(new Request(`http://test${path}`, {
      method: 'POST', headers: headers(), body: 'x'.repeat(LIMIT + 1),
    }))

    expect(response.status).toBe(413)
  })
})

it('上限內的分段本文完整轉送', async () => {
  received = []
  const body = JSON.stringify({ name: '租戶'.repeat(1000) })
  const response = await send('/api/bff/admin/tenants', headers(), [body.slice(0, 7), body.slice(7)], true)

  expect(response.status).toBe(200)
  expect(received).toEqual([body])
})

it('登入本文不是 JSON 時回 400', async () => {
  const response = await send('/api/auth/login', headers(), ['{'], true)

  expect(response.status).toBe(400)
})
