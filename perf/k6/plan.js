// 各情境的階段表。CAPACITY 是 breakpoint 量到的單副本可持續上限，其餘速率由它推導。
export function plan(scenario, env) {
  const num = (name, fallback) => (env[name] ? Number(env[name]) : fallback);
  const capacity = num('CAPACITY', 400);
  const mix = env.MIX || 'mixed';
  const warmup = (rate) => ({ name: 'warmup', rate, seconds: 20, mix, judged: false });
  const phase = (name, rate, seconds, extra) => ({ name, rate, seconds, mix, ...extra });
  const report = { judged: false };
  const series = (prefix, count, rate, seconds, extra) =>
    Array.from({ length: count }, (_, i) => phase(`${prefix}_${String(i + 1).padStart(2, '0')}`, rate, seconds, extra));
  const ladder = (start, factor, count, extra) =>
    Array.from({ length: count }, (_, i) => {
      const rate = Math.round(start * factor ** i);
      return phase(`step_${String(i + 1).padStart(2, '0')}_${rate}`, rate, num('STEP_SECONDS', 30), extra);
    });

  const plans = {
    load: () => [
      warmup(capacity * 0.2),
      phase('level_25', capacity * 0.25, 120),
      phase('level_50', capacity * 0.5, 120),
      phase('level_75', capacity * 0.75, 120),
    ],
    // CI 用：流量遠低於容量，只抓「明顯變慢或壞掉」，不量容量。
    // 共用機器的停頓會推高尾端，所以看各類型的中位數（ADR-053）；bearer 另看 P80，抓只影響一部分請求的變慢。
    gate: () => [
      { ...warmup(num('STEADY', 300)), seconds: 30, vus: 150 },
      phase('steady', num('STEADY', 300), 30, {
        vus: 150,
        dropRate: 0.01,
        byType: {
          bearer: ['med<3', 'p(80)<3.5'],
          invalid: ['med<3'],
          scope: ['med<3'],
          signature: ['med<4.4'],
        },
      }),
    ],
    breakpoint: () => [
      warmup(num('START', 100)),
      ...ladder(num('START', 100), num('FACTOR', 1.3), num('STEPS', 12), { abort: true }),
    ],
    lb: () => [
      { name: 'warmup', exec: 'lbProbe', rate: 500, seconds: 10, judged: false },
      ...ladder(num('START', 2000), 1.5, num('STEPS', 8), { exec: 'lbProbe', abort: true }),
    ],
    spike: () => {
      const steady = num('STEADY', capacity * 0.3);
      return [
        warmup(steady),
        phase('steady', steady, 60),
        phase('spike', steady * 5, 30, report),
        ...series('recovery', 9, steady, 10),
      ];
    },
    overload: () => [
      warmup(capacity * 0.3),
      phase('steady', capacity * 0.5, 30),
      phase('overload', capacity * 2, 60, report),
      ...series('recovery', 9, capacity * 0.5, 10),
    ],
    soak: () => [warmup(capacity * 0.2), ...series('soak', 6, capacity * 0.5, num('SOAK_SECONDS', 1800) / 6)],
    // run.sh 依這張表的秒數停啟相依服務。
    dependency: () => {
      const rate = capacity * 0.5;
      return [
        warmup(rate),
        phase('steady', rate, 30),
        phase('redis_down', rate, 20),
        phase('redis_recovered', rate, 40),
        phase('rabbitmq_down', rate, 20),
        phase('rabbitmq_recovered', rate, 40),
        // 資料庫停止時驗證必然失敗，只記錄失敗方式。
        phase('postgres_down', rate, 20, report),
        phase('postgres_recovering', rate, 20, report),
        phase('postgres_recovered', rate, 40),
      ];
    },
    'control-plane': () => {
      const rate = capacity * 0.4;
      const admin = num('ADMIN_RATE', 10);
      return [
        warmup(rate),
        phase('validate_only', rate, 60),
        phase('with_admin', rate, 90, { adminRate: admin }),
        phase('with_admin_export', rate, 90, { adminRate: admin, exportRate: num('EXPORT_RATE', 0.2) }),
      ];
    },
    // 驗證、管理、匯出與下載都有流量；run.sh 在 traced 段追蹤配置。
    allocations: () => [
      warmup(capacity * 0.4),
      phase('traced', capacity * 0.4, 90, { adminRate: num('ADMIN_RATE', 10), exportRate: num('EXPORT_RATE', 0.5) }),
    ],
    // run.sh 先放入大量到期稽核；清理、到期與閒置掃描落在這段期間，切成 10 秒一段才看得出哪一段受影響。
    maintenance: () => [warmup(capacity * 0.2), ...series('maintenance', 24, capacity * 0.5, 10)],
    console: () => [
      { name: 'warmup', exec: 'consoleTraffic', rate: 10, seconds: 10, judged: false },
      { name: 'console', exec: 'consoleTraffic', rate: num('CONSOLE_RATE', 50), seconds: 110, p99: 500 },
    ],
  };
  if (!plans[scenario]) throw new Error(`unknown scenario ${scenario}`);
  const phases = plans[scenario]();

  // SHORT=1：整個情境壓到約 10 秒，只驗證腳本與觀測可用（階段太多時只留前幾段）。
  if (env.SHORT === '1') {
    const kept = phases.slice(0, 5);
    const total = kept.reduce((sum, p) => sum + p.seconds, 0);
    return kept.map((p) => ({ ...p, seconds: Math.max(2, Math.round((p.seconds / total) * 10)), abort: false }));
  }
  return phases;
}
