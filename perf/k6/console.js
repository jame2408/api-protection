// 管理介面：靜態首頁與資源、session、BFF 列表轉發。
import http from 'k6/http';
import { Counter, Rate, Trend } from 'k6/metrics';
import { WEB, jwt, manifest } from './lib.js';

const consoleMs = new Trend('console_ms', true);
const consoleErr = new Rate('console_err');
const consoleReqs = new Counter('console_reqs');

// 管理 API 每人每分鐘 300 次（ADR-042）：流量分散到多個登入者，量的才是介面而不是限速。
const USERS = 30;

export function consoleSetup() {
  const tenantId = manifest.samples[0].tenantId;
  const cookies = Array.from({ length: USERS }, (_, i) => {
    const token = jwt('TenantAdmin', tenantId, 7200, `perf-console-${i}`);
    const login = http.post(`${WEB}/api/auth/login`, JSON.stringify({ token }), {
      headers: { 'Content-Type': 'application/json', Origin: WEB },
      jar: new http.CookieJar(),
    });
    if (login.status !== 200) throw new Error(`console login failed: ${login.status}`);
    return Object.entries(login.cookies).map(([name, values]) => `${name}=${values[0].value}`).join('; ');
  });
  const page = http.get(`${WEB}/`);
  const asset = /\/_nuxt\/[^"']+\.js/.exec(page.body);
  return { cookies, asset: asset ? asset[0] : null, tenantId };
}

export function consoleOp(data) {
  const roll = Math.random() * 100;
  let path = `/api/bff/tenants/${data.tenantId}/keys?pageSize=20`;
  if (roll < 20) path = '/';
  else if (roll < 35 && data.asset) path = data.asset;
  else if (roll < 55) path = '/api/auth/session';

  const params = { timeout: '10s', tags: { kind: 'console', name: path.startsWith('/_nuxt') ? '/_nuxt' : path.split('?')[0] } };
  if (path.startsWith('/api/')) {
    params.headers = { Cookie: data.cookies[Math.floor(Math.random() * data.cookies.length)] };
  }
  const response = http.get(`${WEB}${path}`, params);

  let ok = response.status === 200;
  if (ok && path === '/api/auth/session') ok = response.json('user') !== null;
  if (ok && path.startsWith('/api/bff')) ok = Array.isArray(response.json('data'));
  if (ok && path === '/') ok = response.body.includes('_nuxt');
  consoleMs.add(response.timings.duration);
  consoleErr.add(!ok);
  consoleReqs.add(1);
}
