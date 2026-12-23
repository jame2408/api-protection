import { getRequestHeader } from 'h3'
import { isAllowedOrigin } from '../utils/origin'
import { problem } from '../utils/session'

export default defineEventHandler((event) => {
  const allowed = isAllowedOrigin(
    event.method,
    getRequestHeader(event, 'origin'),
    getRequestHeader(event, 'host'),
    getRequestHeader(event, 'sec-fetch-site'),
  )
  if (!allowed) throw problem(403, 'ORIGIN_REJECTED')
})
