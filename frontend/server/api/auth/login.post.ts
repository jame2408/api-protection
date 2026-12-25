import { readLimitedBody } from '../../utils/body'
import { recordLoginFailure, recordRejectedToken, verifyAndRecordLogin } from '../../utils/login-record'
import { oidcEnabled } from '../../utils/oidc-config'
import { prepareSession, problem } from '../../utils/session'
import { MAX_PASTED_TOKEN_LENGTH, readToken } from '../../utils/token'

function parse(raw: string): { token?: unknown } | null {
  try {
    return JSON.parse(raw)
  }
  catch {
    throw problem(400, 'VALIDATION_ERROR')
  }
}

export default defineEventHandler(async (event) => {
  // 接了 IdP 就不能再繞過它（ADR-036 §3）。
  if (oidcEnabled(useRuntimeConfig(event))) throw problem(404, 'NOT_FOUND')

  const body = parse(await readLimitedBody(event))
  const token = typeof body?.token === 'string' ? body.token.trim().replace(/^Bearer\s+/i, '') : ''
  const result = readToken(token, Date.now() / 1000)
  if (!result.ok) {
    if (token) await recordRejectedToken(event, token, MAX_PASTED_TOKEN_LENGTH)
    throw problem(result.errorCode === 'UNSUPPORTED_ROLE' ? 403 : 401, result.errorCode)
  }

  const startSession = await prepareSession(event, token, result.user)
  if (!startSession) {
    await recordLoginFailure(event, 'size')
    throw problem(413, 'SESSION_TOO_LARGE')
  }
  // 讓 API 驗一次簽章並留下登入紀錄。
  const refused = await verifyAndRecordLogin(event, token)
  if (refused) throw problem(401, refused)

  startSession()
  return { user: result.user }
})
