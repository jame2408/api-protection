// 上游回應的轉送。h3 轉送 web stream 時不等 drain：用戶端慢，整份下載就堆在 BFF 的記憶體裡。
import { Readable, Transform } from 'node:stream'
import { pipeline } from 'node:stream/promises'
import type { ReadableStream } from 'node:stream/web'
import { setResponseStatus, type H3Event } from 'h3'

const IDLE_TIMEOUT_MS = 60_000

/** 逾時只限制到回應標頭為止；本文可能是很大的匯出檔。 */
export async function fetchWithHeaderTimeout(url: string, init: RequestInit, timeoutMs: number): Promise<Response> {
  const timeout = new AbortController()
  const timer = setTimeout(() => timeout.abort(), timeoutMs)
  try {
    const signal = init.signal ? AbortSignal.any([init.signal, timeout.signal]) : timeout.signal
    return await fetch(url, { ...init, signal })
  }
  finally {
    clearTimeout(timer)
  }
}

/** 回應送完前用戶端就斷線時中止；用來取消還在等標頭的上游請求。 */
export function clientGone(event: H3Event): AbortSignal {
  const controller = new AbortController()
  const response = event.node.res
  response.once('close', () => {
    if (!response.writableFinished) controller.abort()
  })
  return controller.signal
}

/**
 * 照用戶端的速度轉送本文。任一端中斷就兩端一起關（用戶端看到的是不完整的回應），
 * 超過 idleMs 沒有進展也一樣。
 */
export async function relayResponse(event: H3Event, response: Response, idleMs = IDLE_TIMEOUT_MS) {
  setResponseStatus(event, response.status)
  if (!response.body) return null

  const target = event.node.res
  const source = Readable.fromWeb(response.body as ReadableStream<Uint8Array>)
  source.once('error', () => console.warn('[bff] upstream stream interrupted'))
  const idle = setTimeout(() => {
    console.warn('[bff] stream idle timeout')
    target.destroy()
  }, idleMs)

  // 之後由這裡負責結束回應，h3 不得再寫。
  event._handled = true
  try {
    // 用 Transform 而不是 generator：generator 停在等上游時，pipeline 銷毀不到來源。
    await pipeline(source, new Transform({
      transform(chunk, _encoding, done) {
        idle.refresh()
        done(null, chunk)
      },
    }), target)
  }
  catch {
    // 標頭可能已送出，改不了狀態碼；pipeline 已銷毀兩端。
  }
  finally {
    clearTimeout(idle)
  }
}
