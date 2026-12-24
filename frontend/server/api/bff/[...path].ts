import { getRequestHeader, getRequestURL, setResponseHeader } from 'h3'
import { resolveUpstream } from '../../utils/allowlist'
import { readLimitedBody } from '../../utils/body'
import { clientGone, relayResponse } from '../../utils/relay'
import { endSession, problem, readSession } from '../../utils/session'
import { callUpstream, passRetryAfter } from '../../utils/upstream'

const PASSED_HEADERS = ['content-type', 'content-disposition']

export default defineEventHandler(async (event) => {
  const url = getRequestURL(event)
  const target = resolveUpstream(event.method, url.pathname.slice('/api/bff'.length), url.searchParams)
  if (!target) throw problem(404, 'NOT_FOUND')

  const session = await readSession(event)
  if (!session) throw problem(401, 'UNAUTHORIZED')

  let body: string | undefined
  if (event.method !== 'GET') {
    body = (await readLimitedBody(event)) || undefined
    if (body !== undefined && !getRequestHeader(event, 'content-type')?.startsWith('application/json')) {
      throw problem(400, 'VALIDATION_ERROR')
    }
  }

  const response = await callUpstream(event, target.path, { method: event.method, token: session.token, body, signal: clientGone(event) })
  if (response.status === 401) await endSession(event)

  for (const name of PASSED_HEADERS) {
    const value = response.headers.get(name)
    if (value) setResponseHeader(event, name, value)
  }
  passRetryAfter(event, response)
  return relayResponse(event, response)
})
