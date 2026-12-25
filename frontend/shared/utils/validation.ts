// 表單前置檢查；上限與 api-spec.md §2.7 一致。回傳 null 代表通過。API 仍是最後判定者。

export function checkName(value: string): string | null {
  if (!value.trim()) return '請填寫名稱。'
  return value.length > 200 ? '名稱最多 200 字元。' : null
}

export function checkDescription(value: string): string | null {
  return value.length > 1000 ? '說明最多 1000 字元。' : null
}

export function checkReason(value: string): string | null {
  if (!value.trim()) return '請填寫原因。'
  return value.length > 1000 ? '原因最多 1000 字元。' : null
}

export function checkScopes(scopes: readonly string[]): string | null {
  if (scopes.length === 0) return '至少選擇一個 scope。'
  return scopes.length > 100 ? 'scope 最多 100 個。' : null
}

/** 平台設定可設的最長效期；讀不到設定時只擋超過它的輸入。 */
export const MAX_VALIDITY_DAYS = 365

export function checkExpiresAt(value: string, now: Date = new Date(), maxDays = MAX_VALIDITY_DAYS): string | null {
  const time = Date.parse(value)
  if (Number.isNaN(time)) return '請指定到期時間。'
  if (time <= now.getTime()) return '到期時間必須晚於現在。'
  return time > now.getTime() + maxDays * 86_400_000 ? `到期時間最長為 ${maxDays} 天後。` : null
}

export function checkSubject(value: string): string | null {
  if (!value.trim()) return '請填寫使用者識別碼。'
  return value.length > 200 ? '使用者識別碼最多 200 字元。' : null
}

export function checkJustification(value: string): string | null {
  if (!value.trim()) return '請填寫申請理由。'
  return value.length > 1000 ? '申請理由最多 1000 字元。' : null
}

/** 管理者名單一行一個；識別碼可能含空格或符號，只修剪前後空白。 */
export function parseSubjects(text: string): string[] {
  return [...new Set(text.split('\n').map(s => s.trim()).filter(Boolean))]
}

export function checkSubjects(subjects: readonly string[]): string | null {
  if (subjects.length === 0) return '至少要有一位管理者。'
  if (subjects.length > 50) return '管理者最多 50 人。'
  return subjects.some(s => s.length > 200) ? '管理者識別碼最多 200 字元。' : null
}

const SCOPE_NAME = /^[a-z0-9._-]+:[a-z0-9._-]+$/

export function checkScopeName(value: string): string | null {
  return value.length <= 200 && SCOPE_NAME.test(value)
    ? null
    : 'scope 名稱必須是 resource:action，只能用小寫英數、-、_、.，最多 200 字元。'
}

export function parseCidrList(text: string): string[] {
  return text.split(/[\s,]+/).filter(Boolean)
}

function isCidr(entry: string): boolean {
  const [address, prefix, ...rest] = entry.split('/')
  if (!address || rest.length > 0) return false
  const isV6 = address.includes(':')
  if (prefix !== undefined && (!/^\d{1,3}$/.test(prefix) || Number(prefix) > (isV6 ? 128 : 32))) return false
  if (isV6) return /^[0-9a-fA-F:.]+$/.test(address)
  const octets = address.split('.')
  return octets.length === 4 && octets.every(o => /^\d{1,3}$/.test(o) && Number(o) <= 255)
}

export function checkCidrList(entries: readonly string[]): string | null {
  if (entries.length > 500) return 'IP 白名單最多 500 筆。'
  if (entries.some(e => e === '0.0.0.0/0' || e === '::/0')) return '不可使用 0.0.0.0/0 或 ::/0。'
  const invalid = entries.find(e => !isCidr(e))
  return invalid ? `不是合法的 CIDR：${invalid}` : null
}

export interface RateLimitInput {
  quotaLimit: number
  rateLimit: number
  burstLimit: number
}

export function checkRateLimit(input: RateLimitInput): string | null {
  const values = [input.quotaLimit, input.rateLimit, input.burstLimit]
  if (values.some(v => !Number.isInteger(v) || v <= 0)) return '所有數值都必須是大於 0 的整數。'
  return input.burstLimit < input.rateLimit ? '突發容忍量不可小於速率上限。' : null
}

/** 平台設定可設的最大值；取不到設定時只擋超過它的輸入。 */
export const MAX_GRACE_DAYS = 365

/** 寬限期以小時輸入，送出時轉成 ISO 8601 duration。 */
export function checkGraceHours(hours: number, maxDays?: number): string | null {
  const max = (maxDays ?? MAX_GRACE_DAYS) * 24
  if (Number.isInteger(hours) && hours >= 1 && hours <= max) return null
  return `寬限期須為 1 到 ${max} 之間的整數小時${maxDays ? `（平台上限 ${maxDays} 天）` : ''}。`
}

export function toHourDuration(hours: number): string {
  return `PT${hours}H`
}

export function checkPositive(value: number, label: string): string | null {
  return Number.isFinite(value) && value > 0 ? null : `${label}必須大於 0。`
}

/** 範圍與平台設定 API 一致。 */
const within = (value: number, min: number, max: number) => Number.isInteger(value) && value >= min && value <= max

export function checkAlertSettings(input: { cooldownMinutes: number, rules: { threshold: number, windowMinutes: number }[] }): string | null {
  if (!within(input.cooldownMinutes, 5, 1440)) return '冷卻時間須為 5 到 1440 之間的整數分鐘。'
  if (!input.rules.every(r => within(r.threshold, 1, 100000))) return '門檻須為 1 到 100000 之間的整數。'
  return input.rules.every(r => within(r.windowMinutes, 1, 1440)) ? null : '時間範圍須為 1 到 1440 之間的整數分鐘。'
}

export const RATE_LIMIT_RANGES = {
  managementRequestsPerMinute: { min: 60, max: 10000, name: '每位登入者的請求上限' },
  heavyOperationsPerMinute: { min: 5, max: 1000, name: '每位登入者的較重操作上限' },
  anonymousRequestsPerMinute: { min: 10, max: 10000, name: '每個未登入來源的請求上限' },
}

export function checkSettings(
  input: {
    maxGracePeriodDays: number
    securityEventRetentionDays: number
    auditRetentionDays: number
    maxKeyValidityDaysProduction: number
    maxKeyValidityDaysSandbox: number
    keyExpiryNoticeDays: number
    unusedKeyNoticeDays: number
  } & Record<keyof typeof RATE_LIMIT_RANGES, number>,
): string | null {
  if (!within(input.maxGracePeriodDays, 1, 365)) return '寬限期上限須為 1 到 365 之間的整數天。'
  if (!within(input.securityEventRetentionDays, 7, 365)) return '安全事件保留天數須為 7 到 365 之間的整數。'
  if (!within(input.auditRetentionDays, 365, 3650)) return '稽核紀錄保留天數須為 365 到 3650 之間的整數。'
  if (!within(input.maxKeyValidityDaysProduction, 1, MAX_VALIDITY_DAYS)) return 'Production 金鑰最長效期須為 1 到 365 之間的整數天。'
  if (!within(input.maxKeyValidityDaysSandbox, 1, MAX_VALIDITY_DAYS)) return 'Sandbox 金鑰最長效期須為 1 到 365 之間的整數天。'
  if (!within(input.keyExpiryNoticeDays, 0, 90)) return '到期通知天數須為 0 到 90 之間的整數。'
  if (input.unusedKeyNoticeDays !== 0 && !within(input.unusedKeyNoticeDays, 7, 365)) return '閒置通知天數須為 0，或 7 到 365 之間的整數。'
  for (const [field, { min, max, name }] of Object.entries(RATE_LIMIT_RANGES)) {
    if (!within(input[field as keyof typeof RATE_LIMIT_RANGES], min, max)) return `${name}須為 ${min} 到 ${max} 之間的整數。`
  }
  return null
}
