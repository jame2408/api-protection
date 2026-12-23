// 管理 API 混合流量與稽核匯出。
import http from 'k6/http';
import exec from 'k6/execution';
import { Counter, Rate, Trend } from 'k6/metrics';
import { BASE, jwt, manifest } from './lib.js';

const adminMs = new Trend('admin_ms', true);
const adminErr = new Rate('admin_err');
const adminReqs = new Counter('admin_reqs');
const exportErr = new Rate('export_err');
const exportReqs = new Counter('export_reqs');
const exportLimited = new Counter('export_limit_rejected');

const tokens = {};
function headers(tenantId) {
  tokens[tenantId] = tokens[tenantId] || jwt('TenantAdmin', tenantId);
  return { Authorization: `Bearer ${tokens[tenantId]}`, 'Content-Type': 'application/json' };
}

const pick = (list) => list[Math.floor(Math.random() * list.length)];

function call(op, method, url, body, tenantId, expected) {
  const response = http.request(method, `${BASE}${url}`, body ? JSON.stringify(body) : null, {
    headers: headers(tenantId), timeout: '10s', tags: { kind: 'admin', name: op },
  });
  adminMs.add(response.timings.duration, { op });
  adminReqs.add(1, { op });
  adminErr.add(response.status !== expected, { op });
  return response;
}

export function adminOp() {
  const sample = pick(manifest.samples);
  const tenant = `/api/v1/tenants/${sample.tenantId}`;
  const roll = Math.random() * 100;
  if (roll < 25) {
    call('list-keys', 'GET', `${tenant}/consumers/${sample.consumerId}/keys?pageSize=20`, null, sample.tenantId, 200);
  } else if (roll < 45) {
    call('search-keys', 'GET', `${tenant}/keys?status=Active&name=perf-1&pageSize=20`, null, sample.tenantId, 200);
  } else if (roll < 65) {
    call('get-key', 'GET', `${tenant}/keys/${sample.keyId}`, null, sample.tenantId, 200);
  } else if (roll < 85) {
    call('audit-search', 'GET', `${tenant}/audit-logs?pageSize=20`, null, sample.tenantId, 200);
  } else {
    // 建立後立刻撤銷，Active 數量維持穩定。
    const name = `load-${exec.vu.idInTest}-${exec.vu.iterationInScenario}-${Date.now()}`;
    const created = call('create-key', 'POST', `${tenant}/consumers/${sample.consumerId}/keys`, {
      name, environment: 'Sandbox', scopes: ['orders:read'],
      expiresAt: new Date(Date.now() + 86400000).toISOString(),
    }, sample.tenantId, 201);
    if (created.status === 201) {
      call('revoke-key', 'POST', `${tenant}/keys/${created.json('keyId')}/revoke`,
        { reason: 'perf cleanup' }, sample.tenantId, 200);
    }
  }
}

let pendingExport = null;

// 只匯出大租戶；每租戶同時進行中的匯出有上限，被拒是預期行為。
export function exportOp() {
  const tenantId = `perf-tenant-${String(exec.scenario.iterationInTest % 10).padStart(4, '0')}`;
  const response = http.post(`${BASE}/api/v1/tenants/${tenantId}/audit-logs/export`, JSON.stringify({
    timeFrom: new Date(Date.now() - 7 * 86400000).toISOString(),
    timeTo: new Date().toISOString(),
    format: 'JSON',
  }), { headers: headers(tenantId), timeout: '10s', tags: { kind: 'export', name: 'export' } });
  const limited = response.status >= 400 && response.status < 500
    && String(response.body).includes('EXPORT_LIMIT_EXCEEDED');
  if (limited) exportLimited.add(1);
  // 下載這個 VU 前一次申請的檔案。
  if (pendingExport) {
    http.get(pendingExport.url, {
      headers: headers(pendingExport.tenantId), responseType: 'none', timeout: '30s', tags: { kind: 'export', name: 'download' },
    });
  }
  pendingExport = response.status === 202
    ? { tenantId, url: `${BASE}/api/v1/tenants/${tenantId}/audit-logs/exports/${response.json('exportId')}` }
    : null;
  exportReqs.add(1);
  exportErr.add(!(response.status === 202 || response.status === 200 || limited));
}
