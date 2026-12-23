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

export function checkExpiresAt(value: string, now: Date = new Date()): string | null {
  const time = Date.parse(value)
  if (Number.isNaN(time)) return '請指定到期時間。'
  return time <= now.getTime() ? '到期時間必須晚於現在。' : null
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

/** 寬限期以小時輸入，送出時轉成 ISO 8601 duration。 */
export function checkGraceHours(hours: number): string | null {
  return Number.isInteger(hours) && hours >= 1 && hours <= 365 * 24 ? null : '寬限期須為 1 到 8760 之間的整數小時。'
}

export function toHourDuration(hours: number): string {
  return `PT${hours}H`
}

export function checkPositive(value: number, label: string): string | null {
  return Number.isFinite(value) && value > 0 ? null : `${label}必須大於 0。`
}
