// e2e 用的假 API（外形依 api-spec.md §3 與 ADR-034 §2）。資料全是假值。
import { randomUUID } from 'node:crypto'
import { createServer } from 'node:http'

const port = Number(process.env.MOCK_API_PORT ?? 4010)
const day = 86_400_000
const iso = offset => new Date(Date.now() + offset).toISOString()
const tenantId = '11111111-1111-4111-8111-111111111111'
const consumerId = '22222222-2222-4222-8222-222222222222'

const tenants = [
  { tenantId, name: '示範租戶 Acme', status: 'Active', createdAt: iso(-200 * day) },
  { tenantId: '33333333-3333-4333-8333-333333333333', name: 'Globex 物流股份有限公司', status: 'Suspended', createdAt: iso(-90 * day) },
]
const consumers = [
  { consumerId, tenantId, name: 'Order Service', description: '處理訂單流程的後端服務', createdAt: iso(-100 * day) },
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
  successorKeyId: null, predecessorKeyId: null, graceDeadline: null,
  ...extra,
})
const keys = [
  makeKey(1, 'order-service-production-key', 'Active'),
  makeKey(2, 'reporting-batch', 'Locked', { lastUsedAt: null }),
  makeKey(3, 'legacy-integration', 'Suspended'),
  makeKey(4, 'rotation-candidate', 'Active'),
]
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
const policy = {
  policyId: '55555555-5555-4555-8555-555555555555', ipAllowlist: ['192.168.1.0/24'],
  rateLimitConfig: { quotaLimit: 10000, quotaPeriod: 'PT1H', rateLimit: 100, burstLimit: 150 },
}

const page = items => ({ data: items, pagination: { nextCursor: null, hasMore: false, totalCount: items.length } })

function send(response, status, body) {
  response.writeHead(status, { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' })
  response.end(JSON.stringify(body))
}
const fail = (response, status, errorCode) => send(response, status, { status, errorCode, traceId: 'fake-trace-id' })

const filterKeys = query => keys.filter(k =>
  (!query.get('status') || k.lifecycleStatus === query.get('status'))
  && (!query.get('environment') || k.environment === query.get('environment'))
  && (!query.get('name') || k.name.includes(query.get('name')))
  && (!query.get('expiresBefore') || k.expiresAt < query.get('expiresBefore'))
  && (!query.get('unusedSince') || (k.lastUsedAt ?? k.createdAt) < query.get('unusedSince')))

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

  let match
  if (path === '/scopes') {
    // 回帶收到的轉送鏈，讓 e2e 能檢查 BFF 送了什麼。
    response.setHeader('content-type', 'application/json')
    return response.end(JSON.stringify({
      data: ['orders:read', 'orders:write', 'payments:read'],
      forwardedFor: request.headers['x-forwarded-for'] ?? null,
    }))
  }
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
  if (path.endsWith('/audit-logs')) return send(response, 200, page(audit))
  if (path.endsWith('/consumers') && method === 'GET') return send(response, 200, page(consumers))
  if (path.match(/^\/tenants\/[^/]+(\/consumers\/[^/]+)?\/keys$/) && method === 'GET') {
    return send(response, 200, page(filterKeys(url.searchParams)))
  }
  if (path.match(/\/consumers\/[^/]+\/keys$/) && method === 'POST') {
    if (keys.some(k => k.name === body.name)) return fail(response, 409, 'KEY_NAME_DUPLICATE')
    const key = makeKey(keys.length + 1, body.name, 'Active', { scopes: body.scopes, environment: body.environment })
    keys.push(key)
    return send(response, 201, { ...key, rawKey: 'apk_fake_sandbox_000000000000000000000000NOTAREALKEY_0000' })
  }
  if ((match = path.match(/\/keys\/([^/]+)(?:\/(.+))?$/))) {
    const key = keys.find(k => k.keyId === match[1])
    if (!key) return fail(response, 404, 'NOT_FOUND')
    if (!match[2]) return send(response, 200, key)
    if (match[2].startsWith('policy')) return send(response, 200, { ...policy, keyId: key.keyId, ...body })
    if (match[2] === 'revoke') {
      if (!body.reason) return fail(response, 400, 'VALIDATION_ERROR:reason_empty')
      key.lifecycleStatus = 'Revoked'
      audit.unshift({ ...audit[0], eventId: randomUUID(), action: 'KEY_REVOKED', resourceId: key.keyId, reason: body.reason, occurredAt: iso(0) })
      return send(response, 200, { keyId: key.keyId, lifecycleStatus: 'Revoked' })
    }
    if (match[2] === 'rotate') {
      key.lifecycleStatus = 'Rotating'
      const next = makeKey(keys.length + 1, key.name, 'Active')
      keys.push(next)
      return send(response, 200, { oldKey: key, newKey: { ...next, rawKey: 'apk_fake_rotated_0000000000NOTAREALKEY_0000' } })
    }
    return fail(response, 409, 'INVALID_STATE_TRANSITION')
  }
  return fail(response, 404, 'NOT_FOUND')
}).listen(port, '127.0.0.1')
