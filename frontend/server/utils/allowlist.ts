// BFF 只轉發這裡列出的「方法＋路徑樣式＋查詢參數」。內部端點（/api/internal、/internal）一律不在清單內。
import { checkScopeName } from '../../shared/utils/validation'

interface Route {
  method: 'GET' | 'POST' | 'PUT'
  pattern: string
  query: readonly string[]
}

const PAGING = ['pageSize', 'cursor']

const get = (pattern: string, query: readonly string[] = []): Route => ({ method: 'GET', pattern, query })
const post = (pattern: string): Route => ({ method: 'POST', pattern, query: [] })
const put = (pattern: string): Route => ({ method: 'PUT', pattern, query: [] })

const TENANT = '/tenants/:tenantId'
const KEY = `${TENANT}/keys/:keyId`
const TEAM = `${TENANT}/teams/:teamId`
const GRANT = `${TENANT}/access-grants/:grantId`

export const ALLOWED_ROUTES: readonly Route[] = [
  get('/admin/tenants', ['status', 'name', ...PAGING]),
  post('/admin/tenants'),
  get('/admin/tenants/:tenantId'),
  post('/admin/tenants/:tenantId/suspend'),
  post('/admin/tenants/:tenantId/reactivate'),

  get(`${TENANT}/consumers`, PAGING),
  post(`${TENANT}/consumers`),
  get(`${TENANT}/consumers/:consumerId`),
  put(`${TENANT}/consumers/:consumerId`),
  get(`${TENANT}/consumers/:consumerId/keys`, ['environment', 'status', 'credentialType', ...PAGING]),
  post(`${TENANT}/consumers/:consumerId/keys`),

  get(`${TENANT}/keys`, ['status', 'environment', 'consumerId', 'name', 'expiresBefore', 'unusedSince', 'credentialType', ...PAGING]),
  get(KEY),
  post(`${KEY}/rotate`),
  post(`${KEY}/suspend`),
  post(`${KEY}/resume`),
  post(`${KEY}/unlock`),
  post(`${KEY}/revoke`),
  get(`${KEY}/policy`),
  put(`${KEY}/policy/ip-allowlist`),
  put(`${KEY}/policy/rate-limit`),
  get('/admin/settings'),
  put('/admin/settings'),
  get('/admin/pepper-usage'),
  post('/admin/users/sign-out'),
  get('/admin/security-alert-settings'),
  put('/admin/security-alert-settings'),
  get('/admin/security-events', ['type', 'subject', 'sourceIp', 'tenantId', 'from', 'to', ...PAGING]),
  get('/admin/security-alerts', ['status', 'type', ...PAGING]),
  post('/admin/security-alerts/:alertId/acknowledge'),
  post('/admin/security-alerts/:alertId/resolve'),

  get('/key-policy'),
  get('/scopes'),
  get('/admin/scopes', ['status', 'owned', 'name', ...PAGING]),
  post('/admin/scopes/:scope/approve'),
  post('/admin/scopes/:scope/reject'),
  put('/admin/scopes/:scope/owner'),
  put('/admin/scopes/:scope/signature-requirement'),

  get(`${TENANT}/teams`, PAGING),
  post(`${TENANT}/teams`),
  get(TEAM),
  put(`${TEAM}/admins`),
  get(`${TEAM}/scopes`),
  post(`${TEAM}/scopes`),
  post(`${TEAM}/access-requests`),
  get(`${TENANT}/access-grants`, ['providerTeamId', 'consumerTeamId', 'status', ...PAGING]),
  get(GRANT),
  post(`${GRANT}/approve`),
  post(`${GRANT}/reject`),
  post(`${GRANT}/amend`),
  post(`${GRANT}/approve-amendment`),
  post(`${GRANT}/reject-amendment`),
  post(`${GRANT}/revoke`),

  get(`${TENANT}/alerts`, ['status', 'severity', 'keyId', ...PAGING]),
  post(`${TENANT}/alerts/:alertId/acknowledge`),
  post(`${TENANT}/alerts/:alertId/resolve`),

  get('/admin/detection-rules', ['isActive', ...PAGING]),
  post('/admin/detection-rules'),
  put('/admin/detection-rules/:ruleId'),
  post('/admin/detection-rules/:ruleId/toggle'),

  get(`${TENANT}/audit-logs`, ['timeFrom', 'timeTo', 'actor', 'action', 'resourceType', 'resourceId', ...PAGING]),
  post(`${TENANT}/audit-logs/export`),
  get(`${TENANT}/audit-logs/exports/:exportId`),
]

// 識別碼只收英數、底線與連字號：句點、斜線與百分號編碼全部擋掉。
const IDENTIFIER = /^[A-Za-z0-9_-]{1,128}$/

// scope 名稱含冒號與句點，是唯一需要先解碼再比對的參數；必有冒號，因此不會是 . 或 ..。
function scopeName(segment: string): string | null {
  let decoded: string
  try {
    decoded = decodeURIComponent(segment)
  }
  catch {
    return null
  }
  return checkScopeName(decoded) === null ? decoded : null
}

export interface UpstreamTarget {
  /** 相對於 API base 的路徑與查詢字串，已編碼。 */
  path: string
}

function matchPath(pattern: string, segments: string[]): string[] | null {
  const parts = pattern.split('/').slice(1)
  if (parts.length !== segments.length) return null

  const resolved: string[] = []
  for (const [index, part] of parts.entries()) {
    const segment = segments[index]!
    if (part === ':scope') {
      const scope = scopeName(segment)
      if (scope === null) return null
      resolved.push(encodeURIComponent(scope))
    }
    else if (part.startsWith(':')) {
      if (!IDENTIFIER.test(segment)) return null
      resolved.push(encodeURIComponent(segment))
    }
    else {
      if (segment !== part) return null
      resolved.push(part)
    }
  }
  return resolved
}

/** path 是 /api/bff 之後、尚未解碼的部分；不在清單內回 null。 */
export function resolveUpstream(method: string, path: string, query: URLSearchParams): UpstreamTarget | null {
  if (!path.startsWith('/')) return null
  const segments = path.split('/').slice(1)

  for (const route of ALLOWED_ROUTES) {
    if (route.method !== method) continue
    const resolved = matchPath(route.pattern, segments)
    if (!resolved) continue

    const forwarded = new URLSearchParams()
    for (const name of route.query) {
      const value = query.get(name)
      if (value !== null && value !== '') forwarded.set(name, value)
    }
    const search = forwarded.size > 0 ? `?${forwarded}` : ''
    return { path: `/api/v1/${resolved.join('/')}${search}` }
  }
  return null
}
