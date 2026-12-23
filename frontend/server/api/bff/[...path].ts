import { getRequestHeader, getRequestURL, readRawBody, setResponseHeader, setResponseStatus } from 'h3'
import { resolveUpstream } from '../../utils/allowlist'
import { endSession, problem, readSession } from '../../utils/session'
import { callUpstream } from '../../utils/upstream'

const MAX_BODY_BYTES = 64 * 1024
const PASSED_HEADERS = ['content-type', 'content-disposition']

export default defineEventHandler(async (event) => {
  const url = getRequestURL(event)
  const target = resolveUpstream(event.method, url.pathname.slice('/api/bff'.length), url.searchParams)
  if (!target) throw problem(404, 'NOT_FOUND')

  const session = await readSession(event)
  if (!session) throw problem(401, 'UNAUTHORIZED')

  let body: string | undefined
  if (event.method !== 'GET') {
    body = (await readRawBody(event)) || undefined
    if (body !== undefined) {
      if (Buffer.byteLength(body) > MAX_BODY_BYTES) throw problem(413, 'PAYLOAD_TOO_LARGE')
      if (!getRequestHeader(event, 'content-type')?.startsWith('application/json')) {
        throw problem(400, 'VALIDATION_ERROR')
      }
    }
  }

  const response = await callUpstream(event, target.path, { method: event.method, token: session.token, body })
  if (response.status === 401) await endSession(event)

  setResponseStatus(event, response.status)
  for (const name of PASSED_HEADERS) {
    const value = response.headers.get(name)
    if (value) setResponseHeader(event, name, value)
  }
  return response.body ?? null
})
