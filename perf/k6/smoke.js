// 每個端點各呼叫一次並檢查回應內容。
import http from 'k6/http';
import { check, sleep } from 'k6';
import { BASE, bearerKeys, invalidKeys, jwt, manifest, machineHeaders, nextSigned } from './lib.js';

function auth(role, tenantId, sub) {
  return { Authorization: `Bearer ${jwt(role, tenantId, 7200, sub)}`, 'Content-Type': 'application/json' };
}

// content 回傳 false 代表內容不符。
function call(name, method, path, headers, body, content) {
  const response = http.request(method, `${BASE}${path}`, body ? JSON.stringify(body) : null,
    { headers, tags: { name } });
  let ok = response.status >= 200 && response.status < 300;
  if (ok && content) ok = content(response);
  check(response, { [name]: () => ok });
  if (!ok) console.error(`${name}: ${response.status} ${String(response.body).slice(0, 300)}`);
  return response;
}

const has = (field, expected) => (r) => (expected === undefined ? r.json(field) !== undefined : r.json(field) === expected);

export function smoke() {
  const run = Date.now().toString(36);
  const platform = auth('PlatformAdmin');
  const security = auth('SecurityAdmin');

  call('health-live', 'GET', '/health/live', {});
  call('health-ready', 'GET', '/health/ready', {});

  const validate = (name, body, content) =>
    call(name, 'POST', '/api/internal/v1/validate-key', machineHeaders(), body, content);
  const bearer = (apiKey, scope) => ({ apiKey, sourceIp: '203.0.113.10', requestedScope: scope, environment: 'Production' });
  validate('validate-bearer', bearer(bearerKeys[0], 'orders:read'), has('valid', true));
  validate('validate-signature', JSON.parse(nextSigned()), has('valid', true));
  const [code, invalid] = invalidKeys[0].split('\t');
  validate('validate-invalid', bearer(invalid, 'orders:read'), has('errorCode', code));
  validate('validate-scope', bearer(bearerKeys[0], 'payments:read'), has('errorCode', 'SCOPE_INSUFFICIENT'));

  const tenantId = call('create-tenant', 'POST', '/api/v1/admin/tenants', platform, { name: `smoke-${run}` },
    has('tenantId')).json('tenantId');
  const tenant = `/api/v1/tenants/${tenantId}`;
  const admin = auth('TenantAdmin', tenantId);
  call('list-tenants', 'GET', '/api/v1/admin/tenants?pageSize=5', platform, null, (r) => r.json('data').length > 0);
  call('get-tenant', 'GET', `/api/v1/admin/tenants/${tenantId}`, platform, null, has('tenantId', tenantId));

  const consumer = (name) => call('register-consumer', 'POST', `${tenant}/consumers`, admin,
    { name, description: 'smoke' }, has('consumerId')).json('consumerId');
  const consumerId = consumer('consumer-a');
  const providerConsumerId = consumer('consumer-b');
  call('list-consumers', 'GET', `${tenant}/consumers`, admin, null, (r) => r.json('data').length === 2);
  call('get-consumer', 'GET', `${tenant}/consumers/${consumerId}`, admin, null, has('consumerId', consumerId));
  call('update-consumer', 'PUT', `${tenant}/consumers/${consumerId}`, admin,
    { name: 'consumer-a', description: 'updated' });

  // 團隊、scope、授權流程。
  const providerAdmin = auth('TenantAdmin', tenantId, 'perf-provider');
  const consumerAdmin = auth('TenantAdmin', tenantId, 'perf-consumer');
  const team = (name, linked, subject) => call('register-team', 'POST', `${tenant}/teams`, admin,
    { name, consumerId: linked, adminSubjects: [subject] }, has('teamId')).json('teamId');
  const providerTeam = team('provider', providerConsumerId, 'perf-provider');
  const consumerTeam = team('consumer', consumerId, 'perf-consumer');
  call('list-teams', 'GET', `${tenant}/teams`, admin, null, (r) => r.json('data').length === 2);
  call('get-team', 'GET', `${tenant}/teams/${providerTeam}`, admin, null, has('teamId', providerTeam));
  call('change-admins', 'PUT', `${tenant}/teams/${providerTeam}/admins`, admin,
    { adminSubjects: ['perf-provider'] });

  const scopes = [`smoke-${run}:read`, `smoke-${run}:write`, `smoke-${run}:delete`];
  for (const scope of scopes) {
    call('register-scope', 'POST', `${tenant}/teams/${providerTeam}/scopes`, providerAdmin, { name: scope });
  }
  call('list-scope-registrations', 'GET', `/api/v1/admin/scopes?name=smoke-${run}`, platform, null,
    (r) => r.json('data').length === 3);
  for (const scope of scopes) {
    call('approve-scope', 'POST', `/api/v1/admin/scopes/${scope}/approve`, platform, { requiresSignature: false });
  }
  call('signature-requirement', 'PUT', `/api/v1/admin/scopes/${scopes[0]}/signature-requirement`, platform,
    { required: false });
  call('assign-scope-owner', 'PUT', `/api/v1/admin/scopes/${scopes[0]}/owner`, platform, { teamId: providerTeam });
  call('list-team-scopes', 'GET', `${tenant}/teams/${providerTeam}/scopes`, providerAdmin);
  const rejected = `smoke-${run}:rejected`;
  call('register-scope', 'POST', `${tenant}/teams/${providerTeam}/scopes`, providerAdmin, { name: rejected });
  call('reject-scope', 'POST', `/api/v1/admin/scopes/${rejected}/reject`, platform, { reason: 'smoke' });
  call('list-scopes', 'GET', '/api/v1/scopes', admin);

  const requestAccess = (names) => call('request-access', 'POST', `${tenant}/teams/${consumerTeam}/access-requests`,
    consumerAdmin, { providerTeamId: providerTeam, scopes: names, justification: 'smoke' }, has('grantId'))
    .json('grantId');
  const grant = requestAccess([scopes[0]]);
  const grantPath = `${tenant}/access-grants/${grant}`;
  call('approve-grant', 'POST', `${grantPath}/approve`, providerAdmin);
  call('list-grants', 'GET', `${tenant}/access-grants`, admin, null, (r) => r.json('data').length === 1);
  call('get-grant', 'GET', grantPath, admin);
  call('amend-grant', 'POST', `${grantPath}/amend`, consumerAdmin, { scopes: [scopes[0], scopes[1]] });
  call('approve-amendment', 'POST', `${grantPath}/approve-amendment`, providerAdmin);
  call('amend-grant', 'POST', `${grantPath}/amend`, consumerAdmin, { scopes });
  call('reject-amendment', 'POST', `${grantPath}/reject-amendment`, providerAdmin, { reason: 'smoke' });
  call('revoke-grant', 'POST', `${grantPath}/revoke`, providerAdmin, { reason: 'smoke' });
  const second = requestAccess([scopes[2]]);
  call('reject-grant', 'POST', `${tenant}/access-grants/${second}/reject`, providerAdmin, { reason: 'smoke' });

  // 金鑰生命週期。
  const create = (name) => call('create-key', 'POST', `${tenant}/consumers/${consumerId}/keys`, admin, {
    name, environment: 'Sandbox', scopes: ['orders:read'],
    expiresAt: new Date(Date.now() + 86400000).toISOString(),
  }, has('rawKey'));
  const keyId = create('smoke-key').json('keyId');
  const key = `${tenant}/keys/${keyId}`;
  call('list-keys', 'GET', `${tenant}/consumers/${consumerId}/keys`, admin, null, (r) => r.json('data').length === 1);
  call('search-keys', 'GET', `${tenant}/keys?name=smoke-key`, admin, null, (r) => r.json('data').length === 1);
  call('get-key', 'GET', key, admin, null, has('keyId', keyId));
  call('get-policy', 'GET', `${key}/policy`, admin);
  call('update-ip-allowlist', 'PUT', `${key}/policy/ip-allowlist`, admin, { ipAllowlist: ['203.0.113.0/24'] });
  call('update-rate-limit', 'PUT', `${key}/policy/rate-limit`, admin,
    { quotaLimit: 1000, quotaPeriod: 'PT1H', rateLimit: 10, burstLimit: 20 });
  call('suspend-key', 'POST', `${key}/suspend`, admin, { reason: 'smoke' });
  call('resume-key', 'POST', `${key}/resume`, admin);
  call('lock-key', 'POST', `/internal/keys/${keyId}/lock`, machineHeaders('KeyLocker'), {
    tenantId, ruleId: manifest.ruleId, severity: 'High', reason: 'smoke',
    detectedAt: new Date().toISOString(), evidence: {},
  });
  call('unlock-key', 'POST', `${key}/unlock`, security);
  call('rotate-key', 'POST', `${key}/rotate`, admin, { gracePeriod: 'PT1H' });
  call('revoke-key', 'POST', `${key}/revoke`, admin, { reason: 'smoke' });
  const leaked = create('smoke-leaked').json('rawKey');
  call('leaked-keys', 'POST', '/internal/security/leaked-keys', machineHeaders('LeakReporter'), { apiKey: leaked });

  // 偵測規則與告警（告警由 seed 建在第一個租戶）。
  const condition = {
    metric: 'REQUEST_RATE', window: 'PT1M', operator: 'GT', threshold: { type: 'static', value: 1000000 },
  };
  const ruleId = call('create-rule', 'POST', '/api/v1/admin/detection-rules', security,
    { name: `smoke-${run}`, condition, action: 'Notify', cooldown: 'PT10M' }, has('ruleId')).json('ruleId');
  call('list-rules', 'GET', '/api/v1/admin/detection-rules', security);
  call('update-rule', 'PUT', `/api/v1/admin/detection-rules/${ruleId}`, security, { cooldown: 'PT5M' });
  call('toggle-rule', 'POST', `/api/v1/admin/detection-rules/${ruleId}/toggle`, security, { isActive: false });
  const seeded = '/api/v1/tenants/perf-tenant-0000/alerts';
  const open = call('list-alerts', 'GET', `${seeded}?status=Open`, security, null, (r) => r.json('data').length > 0);
  const alertId = open.json('data.0.alertId');
  call('acknowledge-alert', 'POST', `${seeded}/${alertId}/acknowledge`, security);
  call('resolve-alert', 'POST', `${seeded}/${alertId}/resolve`, security, { resolution: 'smoke' });

  call('search-audit', 'GET', `${tenant}/audit-logs?pageSize=20`, admin, null, (r) => r.json('data') !== undefined);
  const exportId = call('request-export', 'POST', `${tenant}/audit-logs/export`, admin, {
    timeFrom: new Date(Date.now() - 3600000).toISOString(), timeTo: new Date().toISOString(), format: 'JSON',
  }, has('exportId')).json('exportId');
  // 匯出由背景工作產生（預設每 10 秒一輪）。
  let status = 'Processing';
  for (let i = 0; i < 15 && status === 'Processing'; i++) {
    sleep(1);
    const poll = http.get(`${BASE}${tenant}/audit-logs/exports/${exportId}`, { headers: admin, tags: { name: 'get-export' } });
    status = poll.status !== 200 ? `HTTP ${poll.status}`
      : String(poll.headers['Content-Type']).includes('json') ? poll.json('status') || 'Completed' : 'Completed';
  }
  check(status, { 'get-export': (s) => s === 'Completed' });
  if (status !== 'Completed') console.error(`get-export: ${status}`);

  call('suspend-tenant', 'POST', `/api/v1/admin/tenants/${tenantId}/suspend`, platform, { reason: 'smoke' });
  call('reactivate-tenant', 'POST', `/api/v1/admin/tenants/${tenantId}/reactivate`, platform);
}
