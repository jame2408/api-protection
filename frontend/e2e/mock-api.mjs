// e2e 用的假 API（外形依 api-spec.md §3 與 ADR-034 §2）。資料全是假值。
import { createHash, randomUUID } from 'node:crypto'
import { createServer } from 'node:http'

const port = Number(process.env.MOCK_API_PORT ?? 4010)
const day = 86_400_000
const iso = offset => new Date(Date.now() + offset).toISOString()
const tenantId = '11111111-1111-4111-8111-111111111111'
const consumerId = '22222222-2222-4222-8222-222222222222'
const paymentConsumerId = '99999999-9999-4999-8999-999999999999'
const reportConsumerId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'

const tenants = [
  { tenantId, name: '示範租戶 Acme', status: 'Active', createdAt: iso(-200 * day) },
  { tenantId: '33333333-3333-4333-8333-333333333333', name: 'Globex 物流股份有限公司', status: 'Suspended', createdAt: iso(-90 * day) },
]
const consumers = [
  { consumerId, tenantId, name: 'Order Service', description: '處理訂單流程的後端服務', createdAt: iso(-100 * day) },
  { consumerId: paymentConsumerId, tenantId, name: 'Payment Service', description: '金流服務', createdAt: iso(-80 * day) },
  { consumerId: reportConsumerId, tenantId, name: 'Report Service', description: '報表服務', createdAt: iso(-70 * day) },
]
const makeKey = (index, name, lifecycleStatus, extra = {}) => ({
  keyId: `44444444-4444-4444-8444-44444444444${index}`,
  consumerId, tenantId, name,
  keyPrefix: 'apk_fake_production', truncatedKey: `...fk0${index}`,
  environment: index % 2 ? 'Production' : 'Sandbox',
  scopes: ['orders:read', 'orders:write'],
  lifecycleStatus,
  policyId: '55555555-5555-4555-8555-555555555555',
  createdAt: iso(-60 * day), expiresAt: iso(20 * day), lastUsedAt: iso(-day),
  successorKeyId: null, predecessorKeyId: null, graceDeadline: null, grantId: null,
  credentialType: 'Bearer', algorithm: null, publicKeyThumbprint: null, suspendedBySecurity: false,
  ...extra,
})
const keys = [
  makeKey(1, 'order-service-production-key', 'Active'),
  makeKey(2, 'reporting-batch', 'Locked', { lastUsedAt: null }),
  makeKey(3, 'legacy-integration', 'Suspended'),
  makeKey(4, 'rotation-candidate', 'Active'),
  makeKey(5, 'legacy-payments', 'Active', { scopes: ['payments:read'] }),
  makeKey(6, 'legacy-billing', 'Active', { scopes: ['billing:read'], consumerId: reportConsumerId }),
  makeKey(7, 'pause-me', 'Rotating', { scopes: ['archive:read'], consumerId: reportConsumerId }),
  makeKey(8, 'grace-limit', 'Active', { scopes: ['archive:read'], consumerId: reportConsumerId }),
]
const suspendable = (key, bySecurity) => ['Active', 'Rotating'].includes(key.lifecycleStatus)
  || (key.lifecycleStatus === 'Suspended' && bySecurity && !key.suspendedBySecurity)
// api-spec.md §3.2.5：同一次輪替的另一把。
const rotationPartner = key => key.successorKeyId
  ? keys.find(k => k.keyId === key.successorKeyId)
  : keys.find(k => k.keyId === key.predecessorKeyId && k.successorKeyId === key.keyId)
const alerts = [{
  alertId: '66666666-6666-4666-8666-666666666666', tenantId, ruleId: 'r1', ruleName: 'High Frequency Auth Failure',
  keyId: keys[1].keyId, severity: 'High', status: 'Open', detectedAt: iso(-3600_000),
  details: { metric: 'AUTH_FAILURE_COUNT', threshold: 50, actual: 87, window: 'PT1M' },
}]
const rules = [{
  ruleId: '77777777-7777-4777-8777-777777777777', name: 'High Frequency Auth Failure',
  condition: { metric: 'AUTH_FAILURE_COUNT', window: 'PT1M', operator: 'GT', threshold: { type: 'static', value: 50 } },
  action: 'Lock', cooldown: 'PT10M', isActive: true, createdAt: iso(-30 * day),
}]
const audit = [{
  eventId: '88888888-8888-4888-8888-888888888888', tenantId,
  actor: { type: 'User', id: 'fake-admin', name: '王小明' }, action: 'KEY_SUSPENDED',
  resourceType: 'ApiKey', resourceId: keys[2].keyId,
  snapshotBefore: { status: 'Active' }, snapshotAfter: { status: 'Suspended' }, reason: '調查異常流量',
  context: { sourceIp: '203.0.113.42', userAgent: 'fake-agent', requestId: 'req-fake' },
  correlationId: 'corr-fake', occurredAt: iso(-day),
}]
const platformAudit = [{
  ...audit[0], eventId: '88888888-8888-4888-8888-888888888889', tenantId: 'platform',
  action: 'PLATFORM_SETTINGS_CHANGED', resourceType: 'PlatformSettings', resourceId: 'platform', reason: null,
  snapshotBefore: { maxGracePeriodDays: 7 }, snapshotAfter: { maxGracePeriodDays: 14 },
}]
const policy = {
  policyId: '55555555-5555-4555-8555-555555555555', ipAllowlist: ['192.168.1.0/24'],
  rateLimitConfig: { quotaLimit: 10000, quotaPeriod: 'PT1H', rateLimit: 100, burstLimit: 150 },
}

let settings = {
  maxGracePeriodDays: 7, suspendedTenantBlocksKeys: true, securityEventRetentionDays: 90, auditRetentionDays: 1095,
  managementRequestsPerMinute: 300, heavyOperationsPerMinute: 30, anonymousRequestsPerMinute: 60,
  maxKeyValidityDaysProduction: 365, maxKeyValidityDaysSandbox: 365,
  keyExpiryNoticeDays: 30, unusedKeyNoticeDays: 90, suspendUnusedKeys: false,
  version: '1', updatedAt: null, updatedBy: null,
}

let alertSettings = {
  cooldownMinutes: 60,
  rules: [['KEY_GUESSING', 50, 5], ['TOKEN_FORGERY', 20, 5], ['CROSS_TENANT_ATTEMPT', 1, 5], ['REVOKED_KEY_USED', 10, 60], ['REVOKED_TOKEN_USED', 3, 60]]
    .map(([type, threshold, windowMinutes]) => ({ type, enabled: true, threshold, windowMinutes })),
  version: '0', updatedAt: null, updatedBy: null,
}

const securityEvent = (index, type, reason, extra) => ({
  eventId: `99999999-0000-4000-8000-00000000000${index}`, type, reason, count: 1,
  firstSeenAt: iso(-index * 3600_000), lastSeenAt: iso(-index * 3600_000 + 30_000),
  sourceIp: '203.0.113.9', subject: null, role: null, tenantId: null, targetTenantId: null, keyId: null,
  method: 'GET', route: '/api/v1/tenants/{tenantId}/keys', userAgent: 'fake-agent', ...extra,
})
const securityEvents = [
  securityEvent(1, 'TOKEN_REJECTED', 'expired', { count: 12 }),
  securityEvent(2, 'API_KEY_REJECTED', 'KEY_REVOKED', { sourceIp: '198.51.100.7', tenantId, keyId: keys[0].keyId }),
  securityEvent(3, 'CROSS_TENANT_DENIED', 'tenant', { subject: 'fake-user', role: 'TenantAdmin', targetTenantId: tenantId }),
  // 超出每分鐘組合上限的彙總列：來源欄位是空的。
  securityEvent(4, 'ROLE_DENIED', 'overflow', { count: 340, sourceIp: null, method: null, route: null, userAgent: null }),
]

const securityAlert = (index, type, severity, targetKind, target, extra) => ({
  alertId: `cccccccc-0000-4000-8000-00000000000${index}`, type, severity, status: 'Open', targetKind, target,
  tenantId: null, count: 60, threshold: 50, windowMinutes: 5,
  firstSeenAt: iso(-index * 3600_000), lastSeenAt: iso(-index * 3600_000 + 60_000), raisedAt: iso(-index * 3600_000),
  lastNotifiedAt: null, acknowledgedBy: null, acknowledgedAt: null, resolvedBy: null, resolvedAt: null, resolution: null,
  ...extra,
})
const securityAlerts = [
  securityAlert(1, 'KEY_GUESSING', 'High', 'SourceIp', '198.51.100.7', { count: 120, lastNotifiedAt: iso(-1800_000) }),
  securityAlert(2, 'TOKEN_FORGERY', 'High', 'SourceIp', null, { threshold: 20 }),
  securityAlert(3, 'CROSS_TENANT_ATTEMPT', 'High', 'Subject', 'fake-user', { count: 1, threshold: 1 }),
  securityAlert(4, 'REVOKED_KEY_USED', 'Medium', 'Key', keys[0].keyId, { tenantId, threshold: 10, windowMinutes: 60 }),
  securityAlert(5, 'KEY_GUESSING', 'High', 'SourceIp', '203.0.113.5', {
    status: 'Acknowledged', acknowledgedBy: 'fake-admin', acknowledgedAt: iso(-3600_000),
  }),
  securityAlert(6, 'TOKEN_FORGERY', 'High', 'SourceIp', '192.0.2.44', {
    status: 'Resolved', resolvedBy: 'fake-admin', resolvedAt: iso(-3600_000), resolution: '內部掃描',
  }),
]

/** 清單已由新到舊。每頁三筆好測翻頁。 */
function securityAlertPage(query) {
  const matched = securityAlerts.filter(a => ['status', 'type'].every(name => !query.get(name) || a[name] === query.get(name)))
  const start = Number(query.get('cursor') ?? 0)
  const hasMore = start + 3 < matched.length
  return {
    data: matched.slice(start, start + 3),
    pagination: { nextCursor: hasMore ? String(start + 3) : null, hasMore, totalCount: matched.length },
  }
}

/** 每頁兩筆好測翻頁；和真 API 一樣不回總數。 */
function securityPage(query) {
  // 時間篩選與排序依 firstSeenAt（清單已由新到舊）；tenantId 同時比對目標租戶。
  const matched = securityEvents.filter(e =>
    ['type', 'subject', 'sourceIp'].every(name => !query.get(name) || e[name] === query.get(name))
    && (!query.get('tenantId') || [e.tenantId, e.targetTenantId].includes(query.get('tenantId')))
    && (!query.get('from') || e.firstSeenAt >= query.get('from'))
    && (!query.get('to') || e.firstSeenAt <= query.get('to')))
  const start = Number(query.get('cursor') ?? 0)
  const hasMore = start + 2 < matched.length
  return { data: matched.slice(start, start + 2), pagination: { nextCursor: hasMore ? String(start + 2) : null, hasMore } }
}

const page = items => ({ data: items, pagination: { nextCursor: null, hasMore: false, totalCount: items.length } })

function send(response, status, body) {
  response.writeHead(status, { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' })
  response.end(JSON.stringify(body))
}
const fail = (response, status, errorCode, extra = {}) => send(response, status, { status, errorCode, traceId: 'fake-trace-id', ...extra })

const filterKeys = query => keys.filter(k =>
  (!query.get('status') || k.lifecycleStatus === query.get('status'))
  && (!query.get('credentialType') || k.credentialType === query.get('credentialType'))
  && (!query.get('environment') || k.environment === query.get('environment'))
  && (!query.get('name') || k.name.includes(query.get('name')))
  && (!query.get('expiresBefore') || k.expiresAt < query.get('expiresBefore'))
  && (!query.get('unusedSince') || (k.lastUsedAt ?? k.createdAt) < query.get('unusedSince')))

// Team Access（api-spec.md §3.6）。假資料只做到介面測試需要的規則。
const teams = [{
  teamId: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', tenantId, name: 'payments', consumerId: paymentConsumerId,
  adminSubjects: ['fake-user'], createdAt: iso(-60 * day),
}]
const grants = []
const registry = new Map()
const register = (name, status, ownerTeamId = null, requiresSignature = false) =>
  registry.set(name, { name, status, ownerTeamId, requiresSignature, createdAt: iso(0) })
register('orders:read', 'Approved')
register('orders:write', 'Approved')
register('billing:read', 'Approved')
register('legacy:read', 'Approved')
register('pii:read', 'Approved', null, true)
register('payments:read', 'Approved', teams[0].teamId)
register('payments:refund', 'Approved', teams[0].teamId)
const byName = (a, b) => (a.name < b.name ? -1 : 1)
const ownerOf = name => registry.get(name)?.ownerTeamId ?? null
const assignable = () => [...registry.values()].filter(s => s.status === 'Approved').sort(byName)
  .map(({ name, requiresSignature }) => ({ name, requiresSignature }))
const needsSignature = scopes => scopes.some(s => registry.get(s)?.requiresSignature)

/** 簽章金鑰的欄位（w20 契約）；指紋只需唯一，不必是真的 RFC 7638。 */
function signatureFields(publicKey) {
  if (!publicKey?.startsWith('-----BEGIN PUBLIC KEY-----') || publicKey.includes('PRIVATE')) {
    return { status: 400, errorCode: 'VALIDATION_ERROR:public_key_invalid' }
  }
  const publicKeyThumbprint = createHash('sha256').update(publicKey).digest('base64url')
  if (keys.some(k => k.publicKeyThumbprint === publicKeyThumbprint)) {
    return { status: 409, errorCode: 'PUBLIC_KEY_ALREADY_REGISTERED' }
  }
  return {
    fields: {
      credentialType: 'Signature', algorithm: 'ecdsa-p256-sha256', publicKeyThumbprint,
      keyPrefix: null, truncatedKey: null,
    },
  }
}

function adminScope(scope) {
  const owner = teams.find(t => t.teamId === scope.ownerTeamId)
  return { ...scope, ownerTeamName: owner?.name ?? null, ownerTenantId: owner?.tenantId ?? null }
}

/** 換擁有者的規則（w19 契約）：生效中授權一律擋；會讓別的 Consumer 無法輪替的金鑰需 force。 */
function changeOwner(scope, teamId, force) {
  if (scope.ownerTeamId && grants.some(g => g.status === 'Active' && g.scopes.includes(scope.name))) {
    return { errorCode: 'SCOPE_IN_ACTIVE_GRANT' }
  }
  // teamId 為 null 是收回：scope 停用，所有現存金鑰都受影響。
  const target = teams.find(t => t.teamId === teamId)
  const affected = keys.filter(k => !['Revoked', 'Expired'].includes(k.lifecycleStatus)
    && k.scopes.includes(scope.name) && k.consumerId !== target?.consumerId)
  if (affected.length > 0 && !force) {
    return { errorCode: 'SCOPE_IN_USE', affectedKeys: affected.length, affectedTenants: 1 }
  }
  scope.ownerTeamId = teamId
  scope.status = teamId ? 'Approved' : 'Disabled'
  return null
}

function checkGrant(grantId, forConsumer, scopes) {
  if (!grantId) {
    const own = teams.find(t => t.consumerId === forConsumer)?.teamId
    return scopes.some(s => ownerOf(s) && ownerOf(s) !== own) ? 'SCOPE_NOT_GRANTED' : null
  }
  const grant = grants.find(g => g.grantId === grantId && g.consumerId === forConsumer)
  if (!grant) return 'GRANT_NOT_FOUND'
  if (grant.status !== 'Active') return 'GRANT_NOT_ACTIVE'
  return scopes.every(s => grant.scopes.includes(s)) ? null : 'SCOPE_NOT_GRANTED'
}

function teamAccess(response, method, path, query, body, claims) {
  const isAdmin = team => team.adminSubjects.includes(claims.sub)
  const teamView = team => ({ ...team, isAdmin: isAdmin(team) })
  const grantView = (grant) => {
    const provider = teams.find(t => t.teamId === grant.providerTeamId)
    const consumer = teams.find(t => t.teamId === grant.consumerTeamId)
    return {
      ...grant, providerTeamName: provider.name, consumerTeamName: consumer.name,
      isProviderAdmin: isAdmin(provider), isConsumerAdmin: isAdmin(consumer),
    }
  }
  const reply = (status, data) => (send(response, status, data), true)
  const refuse = (status, errorCode) => (fail(response, status, errorCode), true)
  let match

  if (path === '/admin/scopes' && method === 'GET') {
    const owned = query.get('owned')
    return reply(200, page([...registry.values()].filter(s =>
      (!query.get('status') || s.status === query.get('status'))
      && (!owned || String(s.ownerTeamId !== null) === owned)
      && (!query.get('name') || s.name.includes(query.get('name')))).sort(byName).map(adminScope)))
  }
  if ((match = path.match(/^\/admin\/scopes\/([^/]+)\/(owner|approve|reject|signature-requirement)$/))) {
    const scope = registry.get(decodeURIComponent(match[1]))
    if (!scope) return refuse(404, 'NOT_FOUND')
    if (match[2] === 'owner') {
      const problem = changeOwner(scope, body.teamId, body.force)
      if (problem) return reply(409, { status: 409, traceId: 'fake-trace-id', ...problem })
      return reply(200, adminScope(scope))
    }
    if (match[2] === 'signature-requirement') {
      const affected = keys.filter(k => !['Revoked', 'Expired'].includes(k.lifecycleStatus)
        && k.credentialType === 'Bearer' && k.scopes.includes(scope.name))
      if (body.required && affected.length > 0 && !body.force) {
        return reply(409, {
          status: 409, traceId: 'fake-trace-id', errorCode: 'SCOPE_IN_USE',
          affectedKeys: affected.length, affectedTenants: 1,
        })
      }
      scope.requiresSignature = body.required
      return reply(200, adminScope(scope))
    }
    const reopening = match[2] === 'approve' && scope.status === 'Disabled'
    if (scope.status !== 'Pending' && !reopening) return refuse(409, 'INVALID_STATE_TRANSITION')
    if (match[2] === 'approve') {
      scope.status = 'Approved'
      scope.requiresSignature = body.requiresSignature ?? true
      return reply(200, adminScope(scope))
    }
    if (!body.reason) return refuse(400, 'VALIDATION_ERROR:reason_empty')
    registry.delete(scope.name)
    response.writeHead(204)
    response.end()
    return true
  }
  if (path.match(/^\/tenants\/[^/]+\/teams$/)) {
    if (method === 'GET') return reply(200, page(teams.map(teamView)))
    if (teams.some(t => t.name === body.name)) return refuse(409, 'TEAM_NAME_DUPLICATE')
    const team = { teamId: randomUUID(), tenantId, createdAt: iso(0), ...body }
    teams.push(team)
    return reply(201, teamView(team))
  }
  if ((match = path.match(/^\/tenants\/[^/]+\/teams\/([^/]+)(?:\/(.+))?$/))) {
    const team = teams.find(t => t.teamId === match[1])
    if (!team) return refuse(404, 'NOT_FOUND')
    if (!match[2]) return reply(200, teamView(team))
    if (match[2] === 'admins') {
      team.adminSubjects = body.adminSubjects
      return reply(200, teamView(team))
    }
    if (match[2] === 'scopes') {
      if (method === 'GET') {
        const own = [...registry.values()].filter(s => s.ownerTeamId === team.teamId).sort(byName)
        return reply(200, { data: own.map(({ name, status, requiresSignature }) => ({ name, status, requiresSignature })) })
      }
      if (registry.has(body.name)) return refuse(409, 'SCOPE_NAME_DUPLICATE')
      register(body.name, 'Pending', team.teamId, true)
      return reply(201, { name: body.name, ownerTeamId: team.teamId, status: 'Pending' })
    }
    const grant = {
      grantId: randomUUID(), tenantId, providerTeamId: body.providerTeamId, consumerTeamId: team.teamId,
      consumerId: team.consumerId, scopes: body.scopes, pendingScopes: null, status: 'Requested',
      justification: body.justification, decisionReason: null, createdAt: iso(0), updatedAt: iso(0),
    }
    grants.push(grant)
    return reply(201, grantView(grant))
  }
  if (path.match(/^\/tenants\/[^/]+\/access-grants$/)) {
    const status = query.get('status')
    return reply(200, page(grants.filter(g => !status || g.status === status).map(grantView)))
  }
  if ((match = path.match(/^\/tenants\/[^/]+\/access-grants\/([^/]+)(?:\/(.+))?$/))) {
    const grant = grants.find(g => g.grantId === match[1])
    if (!grant) return refuse(404, 'NOT_FOUND')
    const action = match[2]
    if (action === 'approve') grant.status = 'Active'
    if (action === 'reject') Object.assign(grant, { status: 'Rejected', decisionReason: body.reason })
    if (action === 'amend') grant.pendingScopes = body.scopes
    if (action === 'approve-amendment') Object.assign(grant, { scopes: grant.pendingScopes, pendingScopes: null })
    if (action === 'reject-amendment') grant.pendingScopes = null
    if (action === 'revoke') {
      if (!body.reason) return refuse(400, 'VALIDATION_ERROR:reason_empty')
      Object.assign(grant, { status: 'Revoked', pendingScopes: null, decisionReason: body.reason })
      for (const key of keys.filter(k => k.grantId === grant.grantId)) key.lifecycleStatus = 'Revoked'
    }
    return reply(200, grantView(grant))
  }
  return false
}

// 同真 API：以 header.payload 認權杖。
const revokedTokens = new Set()

createServer(async (request, response) => {
  let raw = ''
  for await (const chunk of request) raw += chunk
  const body = raw ? JSON.parse(raw) : {}
  const url = new URL(request.url, 'http://mock')
  const path = url.pathname.replace('/api/v1', '')
  const method = request.method
  if (path === '/ready') return send(response, 200, {})
  if (!request.headers.authorization?.endsWith('FAKE-SIGNATURE-NOT-A-REAL-TOKEN')) {
    return fail(response, 401, 'UNAUTHORIZED')
  }

  const signed = request.headers.authorization.slice(0, request.headers.authorization.lastIndexOf('.'))
  if (revokedTokens.has(signed)) {
    response.setHeader('www-authenticate', 'Bearer error="invalid_token"')
    return fail(response, 401, 'TOKEN_REVOKED')
  }

  let match
  const claims = JSON.parse(Buffer.from(request.headers.authorization.split('.')[1], 'base64url'))
  // 模擬限速：fake-throttled 登得進來但其他查詢都超量，fake-throttled-login 連登入驗證都超量。
  if (claims.sub === 'fake-throttled-login' || (claims.sub === 'fake-throttled' && path !== '/console/sessions')) {
    response.setHeader('retry-after', '12')
    return fail(response, 429, 'RATE_LIMITED')
  }
  if (path === '/console/sessions' && method === 'POST') {
    response.writeHead(204)
    return response.end()
  }
  if (path === '/console/sessions' && method === 'DELETE') {
    // 模擬作廢失敗。
    if (claims.sub === 'fake-revoke-down') return fail(response, 500, 'INTERNAL_ERROR')
    revokedTokens.add(signed)
    response.writeHead(204)
    return response.end()
  }
  if (path === '/admin/pepper-usage' && method === 'GET') {
    return send(response, 200, { previousPepperConfigured: false, keysNotOnCurrentPepper: 0, tenants: [] })
  }
  if (path === '/key-policy' && method === 'GET') {
    return send(response, 200, {
      maxValidityDays: { production: settings.maxKeyValidityDaysProduction, sandbox: settings.maxKeyValidityDaysSandbox },
    })
  }
  if (path === '/scopes') {
    // 回帶收到的轉送鏈，讓 e2e 能檢查 BFF 送了什麼。
    response.setHeader('content-type', 'application/json')
    return response.end(JSON.stringify({
      data: assignable(),
      forwardedFor: request.headers['x-forwarded-for'] ?? null,
    }))
  }
  if (path === '/admin/settings') {
    if (method === 'PUT') {
      if (body.version !== settings.version) return fail(response, 409, 'CONFLICT')
      const { confirmAuditDeletion, ...values } = body
      if (values.auditRetentionDays < settings.auditRetentionDays && confirmAuditDeletion !== true) {
        return fail(response, 409, 'AUDIT_RETENTION_SHORTENED', { affectedAuditEntries: 1234, affectedAuditEntriesCapped: false })
      }
      settings = { ...settings, ...values, version: String(Number(settings.version) + 1), updatedAt: iso(0), updatedBy: claims.sub }
    }
    return send(response, 200, settings)
  }
  if (path === '/admin/security-alert-settings') {
    if (method === 'PUT') {
      if (body.version !== alertSettings.version) return fail(response, 409, 'CONFLICT')
      alertSettings = { ...alertSettings, ...body, version: String(Number(alertSettings.version) + 1), updatedAt: iso(0), updatedBy: claims.sub }
    }
    return send(response, 200, alertSettings)
  }
  // api-spec：POST /admin/users/sign-out。只回應，不真的作廢，免得影響其他案例。
  if (path === '/admin/users/sign-out' && method === 'POST') {
    if (!body.subject || !body.reason) return fail(response, 400, 'VALIDATION_ERROR')
    return send(response, 200, { subject: body.subject, revokedBefore: iso(0) })
  }
  if (path === '/admin/security-events') return send(response, 200, securityPage(url.searchParams))
  if (path === '/admin/security-alerts') return send(response, 200, securityAlertPage(url.searchParams))
  if ((match = path.match(/^\/admin\/security-alerts\/([^/]+)\/(acknowledge|resolve)$/))) {
    const alert = securityAlerts.find(a => a.alertId === match[1])
    if (!alert) return fail(response, 404, 'NOT_FOUND')
    const resolving = match[2] === 'resolve'
    if (resolving ? alert.status === 'Resolved' : alert.status !== 'Open') return fail(response, 409, 'INVALID_STATE_TRANSITION')
    if (resolving && !body.resolution) return fail(response, 400, 'VALIDATION_ERROR:resolution_required')
    Object.assign(alert, resolving
      ? { status: 'Resolved', resolvedBy: claims.sub, resolvedAt: iso(0), resolution: body.resolution }
      : { status: 'Acknowledged', acknowledgedBy: claims.sub, acknowledgedAt: iso(0) })
    return send(response, 200, alert)
  }
  if (teamAccess(response, method, path, url.searchParams, body, claims)) return
  if (path === '/admin/tenants' && method === 'POST') {
    const tenant = { tenantId: randomUUID(), name: body.name, status: 'Active', createdAt: iso(0) }
    tenants.push(tenant)
    return send(response, 201, tenant)
  }
  if (path.endsWith('/consumers') && method === 'POST') {
    const consumer = { consumerId: randomUUID(), tenantId: path.split('/')[2], name: body.name, description: body.description, createdAt: iso(0) }
    consumers.push(consumer)
    return send(response, 201, consumer)
  }
  if (path === '/admin/tenants' && method === 'GET') return send(response, 200, page(tenants))
  if (path === '/admin/detection-rules' && method === 'GET') return send(response, 200, page(rules))
  if (path.endsWith('/alerts')) return send(response, 200, page(alerts))
  if (path.endsWith('/audit-logs/export')) return send(response, 202, { exportId: 'exp-fake-0001', status: 'Processing' })
  if (path.endsWith('/audit-logs/exports/exp-fake-0001')) {
    response.writeHead(200, {
      'content-type': 'text/csv; charset=utf-8',
      'content-disposition': 'attachment; filename=audit-exp-fake-0001.csv',
    })
    return response.end('eventId,action\nfake,KEY_CREATED\n')
  }
  if (path.endsWith('/tenants/platform/audit-logs')) return send(response, 200, page(platformAudit))
  if (path.endsWith('/audit-logs')) return send(response, 200, page(audit))
  if (path.endsWith('/consumers') && method === 'GET') return send(response, 200, page(consumers))
  if (path.match(/^\/tenants\/[^/]+(\/consumers\/[^/]+)?\/keys$/) && method === 'GET') {
    return send(response, 200, page(filterKeys(url.searchParams)))
  }
  if (path.match(/\/consumers\/[^/]+\/keys$/) && method === 'POST') {
    const refused = checkGrant(body.grantId, path.split('/')[4], body.scopes)
    if (refused) return fail(response, 422, refused)
    if (keys.some(k => k.name === body.name)) return fail(response, 409, 'KEY_NAME_DUPLICATE')
    const maxDays = settings[`maxKeyValidityDays${body.environment}`]
    if (Date.parse(body.expiresAt) > Date.now() + maxDays * day) return fail(response, 422, 'EXPIRES_AT_EXCEEDS_MAX')
    const signed = body.credentialType === 'Signature'
    if (!signed && needsSignature(body.scopes)) return fail(response, 422, 'SIGNATURE_REQUIRED_BY_SCOPE')
    const signature = signed ? signatureFields(body.publicKey) : { fields: {} }
    if (signature.errorCode) return fail(response, signature.status, signature.errorCode)
    const key = makeKey(keys.length + 1, body.name, 'Active', {
      scopes: body.scopes, environment: body.environment, grantId: body.grantId ?? null,
      consumerId: path.split('/')[4], ...signature.fields,
    })
    keys.push(key)
    return send(response, 201, signed ? key : { ...key, rawKey: 'apk_fake_sandbox_000000000000000000000000NOTAREALKEY_0000' })
  }
  if ((match = path.match(/\/keys\/([^/]+)(?:\/(.+))?$/))) {
    const key = keys.find(k => k.keyId === match[1])
    if (!key) return fail(response, 404, 'NOT_FOUND')
    if (!match[2]) return send(response, 200, key)
    if (match[2].startsWith('policy')) return send(response, 200, { ...policy, keyId: key.keyId, ...body })
    if (match[2] === 'revoke') {
      if (!body.reason) return fail(response, 400, 'VALIDATION_ERROR:reason_empty')
      Object.assign(key, { lifecycleStatus: 'Revoked', suspendedBySecurity: false })
      audit.unshift({ ...audit[0], eventId: randomUUID(), action: 'KEY_REVOKED', resourceId: key.keyId, reason: body.reason, occurredAt: iso(0) })
      return send(response, 200, { keyId: key.keyId, lifecycleStatus: 'Revoked' })
    }
    const bySecurity = ['PlatformAdmin', 'SecurityAdmin'].includes(claims.role)
    // 資安層級也可以把租戶下的暫停升級。
    if (match[2] === 'suspend' && suspendable(key, bySecurity)) {
      const partner = body.includeRotationPair ? rotationPartner(key) : undefined
      const paired = partner && suspendable(partner, bySecurity) ? partner : undefined
      for (const target of paired ? [key, paired] : [key]) {
        if (target.lifecycleStatus !== 'Suspended') target.statusBeforeSuspension = target.lifecycleStatus
        Object.assign(target, { lifecycleStatus: 'Suspended', suspendedBySecurity: bySecurity })
      }
      return send(response, 200, { ...key, pairedKeyId: paired?.keyId ?? null })
    }
    // 只恢復在這裡暫停的金鑰：預先放好的 Suspended 金鑰用來測 API 錯誤的顯示。
    if (match[2] === 'resume' && key.statusBeforeSuspension) {
      if (key.suspendedBySecurity && !bySecurity) return fail(response, 403, 'RESUME_REQUIRES_SECURITY_ADMIN')
      Object.assign(key, { lifecycleStatus: key.statusBeforeSuspension, suspendedBySecurity: false })
      return send(response, 200, key)
    }
    if (match[2] === 'rotate') {
      if (Number(body.gracePeriod?.match(/^PT(\d+)H$/)?.[1]) > settings.maxGracePeriodDays * 24) {
        return fail(response, 400, 'VALIDATION_ERROR:grace_period_invalid')
      }
      const grantId = body.grantId ?? key.grantId
      const refused = checkGrant(grantId, key.consumerId, key.scopes)
      if (refused) return fail(response, 422, refused)
      const signed = key.credentialType === 'Signature'
      if (!signed && needsSignature(key.scopes)) return fail(response, 422, 'SIGNATURE_REQUIRED_BY_SCOPE')
      const signature = signed ? signatureFields(body.publicKey) : { fields: {} }
      if (signature.errorCode) return fail(response, signature.status, signature.errorCode)
      key.lifecycleStatus = 'Rotating'
      const next = makeKey(keys.length + 1, key.name, 'Active', {
        scopes: key.scopes, grantId, consumerId: key.consumerId, predecessorKeyId: key.keyId, ...signature.fields,
      })
      key.successorKeyId = next.keyId
      keys.push(next)
      const newKey = signed ? next : { ...next, rawKey: 'apk_fake_rotated_0000000000NOTAREALKEY_0000' }
      return send(response, 200, { oldKey: key, newKey })
    }
    return fail(response, 409, 'INVALID_STATE_TRANSITION')
  }
  return fail(response, 404, 'NOT_FOUND')
}).listen(port, '127.0.0.1')
