// 所有負載情境。每個情境是一串依序的「階段」，各自是一個 open model 的 constant-arrival-rate
// scenario（不因回應變慢而降低送出速率，避免 coordinated omission）。
import http from 'k6/http';
import { Counter, Rate, Trend } from 'k6/metrics';
import { BASE, validate } from './lib.js';
import { adminOp, exportOp } from './admin.js';
import { consoleOp, consoleSetup } from './console.js';
import { smoke as runSmoke } from './smoke.js';
import { plan } from './plan.js';

const SCENARIO = __ENV.SCENARIO || 'smoke';
const phases = SCENARIO === 'smoke' ? [] : plan(SCENARIO, __ENV);

const probeMs = new Trend('probe_ms', true);
const probeErr = new Rate('probe_err');
const probeReqs = new Counter('probe_reqs');

const scenarios = {};
const thresholds = {
  signature_broken: [{ threshold: 'count==0', abortOnFail: true }],
};
const COUNTERS = ['out_5xx', 'out_502_504', 'out_429', 'out_timeout', 'out_conn_error', 'out_wrong_content'];

// vus：一開始就備好的 VU。預設在量測中途才補，補的時候會跟受測系統搶 CPU。
function arrival(exec, name, rate, seconds, start, env, vus) {
  return {
    executor: 'constant-arrival-rate',
    exec,
    rate: Math.max(1, Math.round(rate * 10)),
    timeUnit: '10s',
    duration: `${seconds}s`,
    startTime: `${start}s`,
    preAllocatedVUs: vus || Math.min(500, Math.max(10, Math.ceil(rate * 0.1))),
    maxVUs: Math.min(1500, Math.max(50, Math.ceil(rate))),
    gracefulStop: '6s',
    env: env || {},
    tags: { phase: name },
  };
}

// 依類型的請求數，用來對照遙測寫入量。
for (const type of ['bearer', 'signature', 'invalid', 'scope']) {
  thresholds[`validate_reqs{type:${type}}`] = ['count>=0'];
}

let start = 0;
for (const phase of phases) {
  const tag = `{phase:${phase.name}}`;
  const exec = phase.exec || 'load';
  scenarios[phase.name] = arrival(
    exec, phase.name, phase.rate, phase.seconds, start, { MIX: phase.mix || 'mixed' }, phase.vus);
  // 門檻同時讓 k6 在摘要輸出各階段的子指標。
  const kind = exec === 'consoleTraffic' ? 'console' : exec === 'lbProbe' ? 'probe' : 'validate';
  const judged = phase.judged !== false;
  const abort = judged && phase.abort
    ? { abortOnFail: true, delayAbortEval: `${start + Math.max(1, phase.seconds - 2)}s` }
    : {};
  const latencyLimit = judged && !phase.byType ? `p(99)<${phase.p99 || 50}` : 'max>=0';
  thresholds[`${kind}_ms${tag}`] = [{ threshold: latencyLimit, ...abort }];
  for (const [type, limits] of Object.entries(phase.byType || {})) {
    thresholds[`validate_ms{phase:${phase.name},type:${type}}`] = limits;
  }
  thresholds[`${kind}_err${tag}`] = [{ threshold: judged ? 'rate<=0.001' : 'rate>=0', ...abort }];
  thresholds[`${kind}_reqs${tag}`] = ['count>=0'];
  // 與錯誤率同一標準：停頓瞬間產生器來不及補 VU 的零星丟棄不算失敗。
  const dropLimit = Math.floor(phase.rate * phase.seconds * (phase.dropRate || 0.001));
  thresholds[`dropped_iterations{scenario:${phase.name}}`] = [judged ? `count<=${dropLimit}` : 'count>=0'];
  if (kind === 'validate') {
    for (const counter of COUNTERS) thresholds[`${counter}${tag}`] = ['count>=0'];
  }
  if (phase.adminRate) {
    scenarios[`${phase.name}_admin`] = arrival('admin', phase.name, phase.adminRate, phase.seconds, start);
    thresholds[`admin_ms${tag}`] = ['p(99)<1000'];
    thresholds[`admin_err${tag}`] = ['rate<=0.001'];
    thresholds[`admin_reqs${tag}`] = ['count>=0'];
  }
  if (phase.exportRate) {
    scenarios[`${phase.name}_export`] = arrival('exporter', phase.name, phase.exportRate, phase.seconds, start);
    thresholds[`export_err${tag}`] = ['rate<=0.001'];
    thresholds[`export_reqs${tag}`] = ['count>=0'];
  }
  start += phase.seconds;
}

if (SCENARIO === 'smoke') {
  scenarios.smoke = { executor: 'shared-iterations', exec: 'smoke', vus: 1, iterations: 1, maxDuration: '50s' };
  thresholds.checks = ['rate==1'];
}

export const options = {
  scenarios,
  thresholds,
  summaryTrendStats: ['avg', 'med', 'p(80)', 'p(95)', 'p(99)', 'max', 'count'],
  noCookiesReset: true,
  setupTimeout: '60s',
};

export function setup() {
  return SCENARIO === 'console' ? consoleSetup() : {};
}

export function load() { validate(__ENV.MIX); }
export function admin() { adminOp(); }
export function exporter() { exportOp(); }
export function consoleTraffic(data) { consoleOp(data); }
export function smoke() { runSmoke(); }

export function lbProbe() {
  const response = http.get(`${BASE}/perf/lb-probe`, { tags: { name: 'lb-probe' } });
  probeMs.add(response.timings.duration);
  probeErr.add(response.status !== 200);
  probeReqs.add(1);
}

export function handleSummary(data) {
  return { '/out/k6.json': JSON.stringify({ meta: { scenario: SCENARIO, phases }, data }, null, 1) };
}
