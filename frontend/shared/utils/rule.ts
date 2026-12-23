// 偵測規則表單與 wire 格式的轉換（api-spec.md §3.4.1）。

export interface RuleDraft {
  name: string
  metric: string
  windowMinutes: number
  operator: string
  thresholdType: string
  value: number
  multiplier: number
  baseline: string
  action: string
  cooldownMinutes: number
}

/** 只處理日、時、分、秒；其他形式回 null。 */
export function durationMinutes(duration: string): number | null {
  const match = /^P(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$/.exec(duration)
  if (!match || !match.slice(1).some(Boolean)) return null
  const [days, hours, minutes, seconds] = match.slice(1).map(v => Number(v ?? 0))
  return days! * 1440 + hours! * 60 + minutes! + seconds! / 60
}

export function toRuleBody(draft: RuleDraft) {
  return {
    condition: {
      metric: draft.metric,
      window: minutesDuration(draft.windowMinutes),
      operator: draft.operator,
      threshold: draft.thresholdType === 'static'
        ? { type: 'static', value: draft.value }
        : { type: 'baseline', multiplier: draft.multiplier, baseline: draft.baseline },
    },
    action: draft.action,
    cooldown: minutesDuration(draft.cooldownMinutes),
  }
}

function minutesDuration(minutes: number): string {
  return Number.isInteger(minutes) ? `PT${minutes}M` : `PT${Math.round(minutes * 60)}S`
}

export function checkRuleDraft(draft: RuleDraft): string | null {
  const positive = (v: number) => Number.isFinite(v) && v > 0
  if (!draft.name.trim()) return '請填寫名稱。'
  if (!positive(draft.windowMinutes)) return '偵測時間窗必須大於 0。'
  if (!positive(draft.cooldownMinutes)) return '冷卻時間必須大於 0。'
  if (draft.thresholdType === 'static') return positive(draft.value) ? null : '門檻必須大於 0。'
  return positive(draft.multiplier) ? null : '倍數必須大於 0。'
}
