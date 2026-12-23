// 本站接收請求本文的唯一入口：邊收邊數，超過上限就不再收。
// 不用 h3 的 readRawBody：它整份收進記憶體後才回傳。
import { getRequestHeader, setResponseHeader, type H3Event } from 'h3'
import { problem } from './session'

export const MAX_BODY_BYTES = 64 * 1024

function tooLarge(event: H3Event) {
  // 剩下的本文不讀了，這條連線也不能再重用。
  setResponseHeader(event, 'connection', 'close')
  return problem(413, 'PAYLOAD_TOO_LARGE')
}

/** 沒有本文回空字串；超過上限丟 413。 */
export async function readLimitedBody(event: H3Event): Promise<string> {
  const length = getRequestHeader(event, 'content-length')
  if (Number(length) > MAX_BODY_BYTES) throw tooLarge(event)

  const web = event.web?.request?.body ?? event._requestBody
  if (web instanceof ReadableStream) return readWeb(event, web)
  if (!Number(length) && !getRequestHeader(event, 'transfer-encoding')) return ''
  return readNode(event)
}

async function readWeb(event: H3Event, stream: ReadableStream<Uint8Array>): Promise<string> {
  const chunks: Uint8Array[] = []
  let size = 0
  const reader = stream.getReader()
  for (let read = await reader.read(); !read.done; read = await reader.read()) {
    const chunk = read.value
    size += chunk.byteLength
    if (size > MAX_BODY_BYTES) {
      await reader.cancel()
      throw tooLarge(event)
    }
    chunks.push(chunk)
  }
  return Buffer.concat(chunks).toString('utf8')
}

function readNode(event: H3Event): Promise<string> {
  const request = event.node.req
  return new Promise((resolve, reject) => {
    const chunks: Buffer[] = []
    let size = 0
    const collect = (chunk: Buffer) => {
      size += chunk.length
      if (size <= MAX_BODY_BYTES) return void chunks.push(chunk)
      // 不能 destroy：socket 一關，413 就送不出去。
      request.off('data', collect).pause()
      reject(tooLarge(event))
    }
    request.on('data', collect)
      .once('end', () => resolve(Buffer.concat(chunks).toString('utf8')))
      .once('error', reject)
  })
}
