import { readLimitedBody } from '../../utils/body'
import { oidcEnabled } from '../../utils/oidc-config'
import { problem, startSession } from '../../utils/session'
import { readToken } from '../../utils/token'
import { callUpstream } from '../../utils/upstream'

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
  if (!result.ok) throw problem(result.errorCode === 'UNSUPPORTED_ROLE' ? 403 : 401, result.errorCode)

  // 讓 API 驗一次簽章；所有人為角色都能查 scopes，只有 401 代表 token 本身不被接受。
  const probe = await callUpstream(event, '/api/v1/scopes', { method: 'GET', token })
  await probe.body?.cancel()
  if (probe.status === 401) throw problem(401, 'INVALID_TOKEN')

  if (!await startSession(event, token, result.user)) throw problem(413, 'SESSION_TOO_LARGE')
  return { user: result.user }
})
