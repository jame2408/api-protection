// 共用：設定、資料、JWT、指標、validate-key 流量。
import http from 'k6/http';
import crypto from 'k6/crypto';
import encoding from 'k6/encoding';
import { SharedArray } from 'k6/data';
import { Counter, Rate, Trend } from 'k6/metrics';

export const BASE = __ENV.BASE_URL || 'http://lb:8080';
export const SIGNER = __ENV.SIGNER_URL || 'http://signer:8090';
export const WEB = __ENV.WEB_URL || 'http://web:3000';

const lines = (path) => open(path).split('\n').filter((line) => line.length > 0);
export const bearerKeys = new SharedArray('bearer', () => lines('/data/bearer.txt'));
export const invalidKeys = new SharedArray('invalid', () => lines('/data/invalid.txt'));
export const manifest = JSON.parse(open('/data/manifest.json'));

const validateMs = new Trend('validate_ms', true);
const validateReqs = new Counter('validate_reqs');
const validateErr = new Rate('validate_err');
const outcome = {
  s5xx: new Counter('out_5xx'),
  gateway: new Counter('out_502_504'),
  s429: new Counter('out_429'),
  timeout: new Counter('out_timeout'),
  conn: new Counter('out_conn_error'),
  content: new Counter('out_wrong_content'),
};
// 簽章被判無效或重放代表測試本身壞了，不是受測系統的表現。
const signatureBroken = new Counter('signature_broken');
const staleSignatures = new Counter('signature_discarded_stale');

// 每個 VU 用自己的 sub：管理 API 依登入者限速（ADR-042）。
export function jwt(role, tenantId, ttlSeconds = 7200, sub = `perf-${role}-${__VU}`) {
  const part = (value) => encoding.b64encode(JSON.stringify(value), 'rawurl');
  const now = Math.floor(Date.now() / 1000);
  const claims = { sub, role, iat: now, exp: now + ttlSeconds };
  if (tenantId) claims.tenantId = tenantId;
  const body = `${part({ alg: 'HS256', typ: 'JWT' })}.${part(claims)}`;
  const key = encoding.b64decode(__ENV.PERF_JWT_KEY, 'std');
  return `${body}.${crypto.hmac('sha256', key, body, 'base64rawurl')}`;
}

const machineTokens = {};
/** 服務角色各只能呼叫一個內部端點；預設是 Gateway 用的那一個。 */
export function machineHeaders(role = 'KeyValidator') {
  machineTokens[role] = machineTokens[role] || jwt(role);
  return { Authorization: `Bearer ${machineTokens[role]}`, 'Content-Type': 'application/json' };
}

const pickInt = (n) => Math.floor(Math.random() * n);

// 20% 流量集中在少數熱門金鑰。
export function pickBearer() {
  const hot = Math.min(manifest.hotKeys, bearerKeys.length);
  return bearerKeys[pickInt(100) < 20 ? pickInt(hot) : pickInt(bearerKeys.length)];
}

// 簽章請求向簽署器分批取用：created 只有 300 秒效期，超過 120 秒的直接丟棄。
let queue = [];
let fetchedAt = 0;
const BATCH = 20;
const MAX_AGE_MS = 120000;

export function nextSigned() {
  if (queue.length > 0 && Date.now() - fetchedAt > MAX_AGE_MS) {
    staleSignatures.add(queue.length);
    queue = [];
  }
  if (queue.length === 0) {
    const response = http.get(`${SIGNER}/batch?n=${BATCH}`, { tags: { kind: 'signer', name: 'signer' } });
    if (response.status !== 200) {
      signatureBroken.add(1);
      return null;
    }
    queue = response.body.split('\n').filter((line) => line.length > 0);
    fetchedAt = Date.now();
  }
  return queue.pop();
}

function bearerBody(apiKey, scope) {
  return JSON.stringify({ apiKey, sourceIp: '203.0.113.10', requestedScope: scope, environment: 'Production' });
}

// expect 為 null 表示應該通過驗證，否則是預期的錯誤碼。
function request(mix) {
  const roll = mix === 'mixed' ? pickInt(100) : mix === 'bearer' ? 0 : 60;
  if (roll < 60) return { type: 'bearer', body: bearerBody(pickBearer(), 'orders:read'), expect: null };
  if (roll < 85) return { type: 'signature', body: nextSigned(), expect: null };
  if (roll < 95) {
    const [code, key] = invalidKeys[pickInt(invalidKeys.length)].split('\t');
    return { type: 'invalid', body: bearerBody(key, 'orders:read'), expect: code };
  }
  return { type: 'scope', body: bearerBody(pickBearer(), 'payments:read'), expect: 'SCOPE_INSUFFICIENT' };
}

export function validate(mix) {
  const item = request(mix);
  if (item.body === null) return;

  const response = http.post(`${BASE}/api/internal/v1/validate-key`, item.body, {
    headers: machineHeaders(),
    timeout: '5s',
    tags: { kind: 'validate', type: item.type, name: 'validate-key' },
  });

  let ok = false;
  if (response.status === 200) {
    const result = response.json();
    ok = item.expect === null ? result.valid === true : result.valid === false && result.errorCode === item.expect;
    if (!ok) outcome.content.add(1);
    if (item.type === 'signature'
      && (result.errorCode === 'SIGNATURE_REPLAYED' || result.errorCode === 'SIGNATURE_INVALID')) {
      signatureBroken.add(1);
    }
  } else {
    classify(response);
  }

  validateReqs.add(1, { type: item.type });
  validateMs.add(response.timings.duration, { type: item.type });
  validateErr.add(!ok);
}

function classify(response) {
  if (response.status === 0) {
    (response.error_code === 1050 ? outcome.timeout : outcome.conn).add(1);
  } else if (response.status === 502 || response.status === 504) {
    outcome.gateway.add(1);
  } else if (response.status === 429) {
    outcome.s429.add(1);
  } else if (response.status >= 500) {
    outcome.s5xx.add(1);
  } else {
    outcome.content.add(1);
  }
}
