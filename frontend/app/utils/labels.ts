import type { CredentialType, ScopeStatus } from '~/utils/models'
import type { GrantStatus } from '~~/shared/utils/grant'
import type { KeyStatus, Role } from '~~/shared/utils/roles'

export type BadgeColor = 'success' | 'info' | 'warning' | 'error' | 'neutral'

export interface Label {
  text: string
  color: BadgeColor
}

export const KEY_STATUS: Record<KeyStatus, Label> = {
  Active: { text: '啟用中', color: 'success' },
  Rotating: { text: '輪替中', color: 'info' },
  Locked: { text: '已鎖定', color: 'error' },
  Suspended: { text: '已暫停', color: 'warning' },
  Expired: { text: '已過期', color: 'neutral' },
  Revoked: { text: '已撤銷', color: 'neutral' },
}

export const CREDENTIAL_TYPE: Record<CredentialType, string> = {
  Signature: '簽章金鑰',
  Bearer: 'Bearer 金鑰',
}

export const TENANT_STATUS: Record<string, Label> = {
  Active: { text: '啟用中', color: 'success' },
  Suspended: { text: '已暫停', color: 'warning' },
}

export const GRANT_STATUS: Record<GrantStatus, Label> = {
  Requested: { text: '待審核', color: 'warning' },
  Active: { text: '生效中', color: 'success' },
  Rejected: { text: '已拒絕', color: 'neutral' },
  Revoked: { text: '已收回', color: 'neutral' },
}

export const SCOPE_STATUS: Record<ScopeStatus, Label> = {
  Pending: { text: '待核可', color: 'warning' },
  Approved: { text: '已核可', color: 'success' },
}

export const ALERT_STATUS: Record<string, Label> = {
  Open: { text: '未處理', color: 'error' },
  Acknowledged: { text: '已確認', color: 'warning' },
  Resolved: { text: '已解決', color: 'success' },
}

export const SEVERITY: Record<string, Label> = {
  Low: { text: '低', color: 'neutral' },
  Medium: { text: '中', color: 'info' },
  High: { text: '高', color: 'warning' },
  Critical: { text: '嚴重', color: 'error' },
}

export const ROLE_NAMES: Record<Role, string> = {
  PlatformAdmin: '平台管理員',
  SecurityAdmin: '安全管理員',
  TenantAdmin: '租戶管理員',
  Consumer: 'API 消費者',
}

export const METRICS: Record<string, string> = {
  AUTH_FAILURE_COUNT: '認證失敗次數',
  AUTH_FAILURE_RATE: '認證失敗率',
  REQUEST_RATE: '請求速率',
  GEO_DISTANCE: '地理距離',
}

export const AUDIT_ACTIONS: Record<string, string> = {
  KEY_CREATED: '建立金鑰',
  KEY_ROTATION_INITIATED: '發起輪替',
  KEY_GRACE_PERIOD_EXPIRED: '寬限期結束',
  KEY_REVOKED: '撤銷金鑰',
  KEY_EXPIRED: '金鑰過期',
  KEY_LOCKED: '鎖定金鑰',
  KEY_UNLOCKED: '解鎖金鑰',
  KEY_SUSPENDED: '暫停金鑰',
  KEY_RESUMED: '恢復金鑰',
  POLICY_CREATED: '建立存取策略',
  POLICY_UPDATED: '更新存取策略',
  ANOMALY_DETECTED: '偵測到異常',
  IMPOSSIBLE_TRAVEL_DETECTED: '偵測到異地存取',
  TEAM_REGISTERED: '註冊團隊',
  TEAM_ADMINS_CHANGED: '變更團隊管理者',
  TEAM_SCOPE_REGISTERED: '登錄團隊 scope',
  SCOPE_APPROVED: '核可 scope',
  SCOPE_REJECTED: '拒絕 scope',
  SCOPE_OWNER_CHANGED: '變更 scope 擁有者',
  SCOPE_SIGNATURE_REQUIREMENT_CHANGED: '變更 scope 簽章要求',
  ACCESS_REQUESTED: '申請存取授權',
  ACCESS_APPROVED: '核准存取授權',
  ACCESS_REJECTED: '拒絕存取授權',
  ACCESS_GRANT_AMENDMENT_REQUESTED: '申請修改授權',
  ACCESS_GRANT_AMENDED: '核准授權修改',
  ACCESS_GRANT_AMENDMENT_REJECTED: '拒絕授權修改',
  ACCESS_GRANT_REVOKED: '收回存取授權',
}

export const RESOURCE_TYPES: Record<string, string> = {
  ApiKey: 'API 金鑰',
  AccessPolicy: '存取策略',
  SecurityAlert: '安全警報',
  Team: '團隊',
  AccessGrant: '存取授權',
  Scope: 'Scope',
}

export function options<T extends string>(map: Record<T, string | Label>): { label: string, value: T }[] {
  return (Object.entries(map) as [T, string | Label][]).map(([value, label]) => ({
    value,
    label: typeof label === 'string' ? label : label.text,
  }))
}

/** 下拉選單的「不篩選」值；元件不接受空字串。 */
export const ALL = 'all'

export function formatTime(value: string | null | undefined): string {
  if (!value) return '—'
  return new Intl.DateTimeFormat('zh-TW', { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value))
}

/** datetime-local 的值（本地時間）轉 ISO 8601；空值回 undefined。 */
export function toIso(value: string): string | undefined {
  const time = Date.parse(value)
  return Number.isNaN(time) ? undefined : new Date(time).toISOString()
}

export function daysFromNow(days: number): string {
  return new Date(Date.now() + days * 86_400_000).toISOString()
}
