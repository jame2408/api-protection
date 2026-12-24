import { createServer, request as httpRequest, type IncomingMessage, type ServerResponse } from 'node:http'
import type { AddressInfo } from 'node:net'
import { createApp, eventHandler, toNodeListener } from 'h3'
import { afterEach, describe, expect, it } from 'vitest'
import { clientGone, fetchWithHeaderTimeout, relayResponse } from '../server/utils/relay'

const CHUNK = Buffer.alloc(64 * 1024, 'a')
const closers: (() => void)[] = []

afterEach(() => {
  for (const close of closers.splice(0)) close()
})

async function listen(handler: (request: IncomingMessage, response: ServerResponse) => void): Promise<string> {
  const server = createServer(handler)
  await new Promise<void>(resolve => server.listen(0, '127.0.0.1', resolve))
  closers.push(() => {
    server.closeAllConnections()
    server.close()
  })
  return `http://127.0.0.1:${(server.address() as AddressInfo).port}`
}

/** 模擬 BFF：抓上游回應後原樣轉送。 */
async function proxy(upstream: string, idleMs?: number): Promise<string> {
  const app = createApp().use(eventHandler(async event =>
    relayResponse(event, await fetch(upstream, { signal: clientGone(event) }), idleMs)))
  return listen(toNodeListener(app))
}

/** 盡快寫出 total 個區塊，照 Node 的背壓等 drain；回報寫出多少、是否在寫完前被關閉。 */
function producer(total: number) {
  const state = { sent: 0, aborted: false }
  const handler = (_: IncomingMessage, response: ServerResponse) => {
    response.writeHead(200, { 'content-type': 'text/csv' })
    response.once('close', () => {
      state.aborted = !response.writableFinished
    })
    const write = () => {
      while (state.sent < total && !response.destroyed) {
        state.sent++
        if (!response.write(CHUNK)) return void response.once('drain', write)
      }
      if (!response.destroyed) response.end()
    }
    write()
  }
  return { state, handler }
}

function download(url: string): Promise<IncomingMessage> {
  return new Promise((resolve, reject) => {
    httpRequest(url, resolve).once('error', reject).end()
  })
}

/** 讀到結束或中斷為止。 */
function drain(response: IncomingMessage): Promise<{ bytes: number, complete: boolean }> {
  return new Promise((resolve) => {
    let bytes = 0
    response.on('data', (chunk: Buffer) => (bytes += chunk.length))
    response.on('error', () => {})
    response.once('close', () => resolve({ bytes, complete: response.complete }))
    response.resume()
  })
}

const sleep = (ms: number) => new Promise(resolve => setTimeout(resolve, ms))

describe('下載轉送', () => {
  it('用戶端不讀時上游跟著停下，讀完後內容完整', async () => {
    const total = 1600
    const source = producer(total)
    const response = await download(await proxy(await listen(source.handler)))
    response.pause()

    await sleep(500)
    // 只允許各層緩衝區的量：遠小於 100 MiB 全量。
    expect(source.state.sent * CHUNK.length).toBeLessThan(32 * 1024 * 1024)

    const result = await drain(response)
    expect(result).toEqual({ bytes: total * CHUNK.length, complete: true })
  })

  it('用戶端中途斷線就取消上游', async () => {
    const source = producer(1600)
    const response = await download(await proxy(await listen(source.handler)))
    response.destroy()

    await expect.poll(() => source.state.aborted).toBe(true)
  })

  it('上游中途中斷時關閉連線，不掛著也不假裝完整', async () => {
    const upstream = await listen((_, response) => {
      response.writeHead(200, { 'content-type': 'text/csv' })
      response.write(CHUNK, () => setTimeout(() => response.destroy(), 50))
    })
    const result = await drain(await download(await proxy(upstream)))

    expect(result.complete).toBe(false)
  })

  it('串流停滯超過閒置上限就中止，兩端都關閉', async () => {
    let upstreamClosed = false
    const upstream = await listen((_, response) => {
      response.writeHead(200, { 'content-type': 'text/csv' })
      response.write(CHUNK)
      response.once('close', () => (upstreamClosed = true))
    })
    const result = await drain(await download(await proxy(upstream, 200)))

    expect(result.complete).toBe(false)
    await expect.poll(() => upstreamClosed).toBe(true)
  })

  it('持續有進展就不受閒置上限限制', async () => {
    const upstream = await listen((_, response) => {
      response.writeHead(200)
      let sent = 0
      const timer = setInterval(() => {
        if (++sent < 8) return void response.write('x')
        clearInterval(timer)
        response.end('x')
      }, 60)
    })
    const result = await drain(await download(await proxy(upstream, 200)))

    expect(result).toEqual({ bytes: 8, complete: true })
  })

  it('上游停滯中用戶端斷線，也要取消上游', async () => {
    let upstreamClosed = false
    const upstream = await listen((_, response) => {
      response.writeHead(200)
      response.write('x')
      response.once('close', () => (upstreamClosed = true))
    })
    const response = await download(await proxy(upstream))
    response.once('data', () => response.destroy())

    await expect.poll(() => upstreamClosed).toBe(true)
  })

  it('等回應標頭時用戶端斷線，也要取消上游', async () => {
    let received = false
    let upstreamClosed = false
    const upstream = await listen((_, response) => {
      received = true
      response.once('close', () => (upstreamClosed = true))
    })
    const request = httpRequest(await proxy(upstream))
    request.on('error', () => {})
    request.end()
    await expect.poll(() => received).toBe(true)
    request.destroy()

    await expect.poll(() => upstreamClosed).toBe(true)
  })

  it('沒有本文的回應原樣結束', async () => {
    const upstream = await listen((_, response) => response.writeHead(204).end())
    const response = await download(await proxy(upstream))

    expect(response.statusCode).toBe(204)
    expect(await drain(response)).toEqual({ bytes: 0, complete: true })
  })
})

describe('上游逾時', () => {
  it('只限制等到回應標頭的時間', async () => {
    const silent = await listen(() => {})
    await expect(fetchWithHeaderTimeout(silent, {}, 100)).rejects.toThrow()

    const slowBody = await listen((_, response) => {
      response.writeHead(200)
      response.flushHeaders()
      setTimeout(() => response.end('done'), 300)
    })
    const response = await fetchWithHeaderTimeout(slowBody, {}, 100)
    expect(await response.text()).toBe('done')
  })
})
