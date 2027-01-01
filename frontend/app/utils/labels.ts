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
  Disabled: { text: '已停用', color: 'neutral' },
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

/** 安全事件的角色欄另外會出現服務用的角色，它們不能登入介面。 */
export const EVENT_ROLE_NAMES: Record<string, string> = {
  ...ROLE_NAMES,
  KeyValidator: '金鑰驗證服務',
  LeakReporter: '洩漏通報服務',
  KeyLocker: '金鑰鎖定服務',
  System: '系統（舊）',
}

export const SECURITY_EVENT_TYPES: Record<string, string> = {
  TOKEN_REJECTED: '登入權杖遭拒',
  ROLE_DENIED: '角色不足',
  CROSS_TENANT_DENIED: '跨租戶存取遭拒',
  CROSS_TENANT_ACCESS: '平台角色存取租戶資料',
  API_KEY_REJECTED: 'API 金鑰驗證失敗',
  SIGNATURE_REJECTED: '請求簽章遭拒',
  CONSOLE_LOGIN_SUCCEEDED: '管理介面登入成功',
  CONSOLE_LOGOUT: '管理介面登出',
  RATE_LIMITED: '請求遭限速',
  AUDIT_ACCESSED: '讀取稽核與安全紀錄',
}

/** 沒列到的原因（多為錯誤碼）原樣顯示。 */
export const SECURITY_EVENT_REASONS: Record<string, string> = {
  missing: '未帶權杖',
  expired: '已過期',
  invalid_signature: '簽章不符',
  invalid_claims: '宣告不合規定',
  invalid: '格式不合',
  revoked: '權杖已登出',
  signed_out: '使用者已被強制登出',
  unknown_client: '用戶端未登記',
  agent_not_allowed: 'AI 代理人不能執行這個操作',
  agent_sandbox_only: 'AI 代理人只能變更 Sandbox 金鑰',
  agent_signature_key_only: 'AI 代理人不能建立或輪替 Bearer 金鑰',
  audit: '查詢稽核紀錄',
  export: '下載稽核匯出檔',
  security_events: '查詢安全事件',
  login_state: '登入狀態不符',
  login_expired: '登入流程逾時或重複使用',
  login_idp: '身分提供者未完成登入',
  login_role: '角色不能使用管理介面',
  login_size: '登入資訊太大',
  login_rejected: '管理介面不接受這個權杖',
  tenant: '存取其他租戶',
  consumer: '存取其他 Consumer',
  user: '登入者超過每分鐘請求上限',
  heavy: '登入者超過每分鐘較重操作上限',
  anonymous: '未登入來源超過每分鐘請求上限',
  agent: 'AI 代理人超過每分鐘請求上限',
  agent_heavy: 'AI 代理人超過每分鐘較重操作上限',
  overflow: '該分鐘的來源組合過多，已合併為一筆且不記來源',
}

export const SECURITY_ALERT_TYPES: Record<string, { name: string, eventType: string, description: string }> = {
  KEY_GUESSING: {
    name: '猜測金鑰', eventType: 'API_KEY_REJECTED',
    description: '同一來源 IP 一直送出不存在或格式錯誤的金鑰。',
  },
  TOKEN_FORGERY: {
    name: '偽造登入權杖', eventType: 'TOKEN_REJECTED',
    description: '同一來源 IP 一直送出簽章或內容不合的登入權杖。',
  },
  CROSS_TENANT_ATTEMPT: {
    name: '嘗試跨租戶存取', eventType: 'CROSS_TENANT_DENIED',
    description: '同一使用者試圖存取其他租戶的資料。',
  },
  REVOKED_KEY_USED: {
    name: '使用已撤銷的金鑰', eventType: 'API_KEY_REJECTED',
    description: '同一把已撤銷的金鑰仍有人拿來呼叫。',
  },
  REVOKED_TOKEN_USED: {
    name: '使用已登出的權杖', eventType: 'TOKEN_REJECTED',
    description: '同一使用者已登出的登入權杖仍有人拿來呼叫。',
  },
}

export const SECURITY_ALERT_STATUS: Record<string, Label> = {
  Open: { text: '未處理', color: 'error' },
  Acknowledged: { text: '已確認', color: 'warning' },
  Resolved: { text: '已結案', color: 'success' },
}

export const SECURITY_ALERT_TARGETS: Record<string, string> = {
  SourceIp: '來源 IP',
  Subject: '使用者',
  Key: '金鑰',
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
  SCOPE_DISABLED: '停用 scope',
  SCOPE_SIGNATURE_REQUIREMENT_CHANGED: '變更 scope 簽章要求',
  ACCESS_REQUESTED: '申請存取授權',
  ACCESS_APPROVED: '核准存取授權',
  ACCESS_REJECTED: '拒絕存取授權',
  ACCESS_GRANT_AMENDMENT_REQUESTED: '申請修改授權',
  ACCESS_GRANT_AMENDED: '核准授權修改',
  ACCESS_GRANT_AMENDMENT_REJECTED: '拒絕授權修改',
  ACCESS_GRANT_REVOKED: '收回存取授權',
  TENANT_CREATED: '建立租戶',
  TENANT_SUSPENDED: '暫停租戶',
  TENANT_REACTIVATED: '重新啟用租戶',
  CONSUMER_REGISTERED: '註冊 Consumer',
  CONSUMER_UPDATED: '修改 Consumer',
  DETECTION_RULE_CREATED: '建立偵測規則',
  DETECTION_RULE_UPDATED: '修改偵測規則',
  DETECTION_RULE_TOGGLED: '啟停偵測規則',
  ALERT_ACKNOWLEDGED: '確認警報',
  ALERT_RESOLVED: '解決警報',
  AUDIT_EXPORT_REQUESTED: '申請稽核匯出',
  PLATFORM_SETTINGS_CHANGED: '修改平台設定',
  SECURITY_ALERT_SETTINGS_CHANGED: '修改安全告警設定',
  SECURITY_ALERT_ACKNOWLEDGED: '確認安全告警',
  SECURITY_ALERT_RESOLVED: '結案安全告警',
  USER_SIGNED_OUT: '強制登出使用者',
  AUDIT_PURGED: '清除到期稽核紀錄',
}

export const RESOURCE_TYPES: Record<string, string> = {
  ApiKey: 'API 金鑰',
  AccessPolicy: '存取策略',
  SecurityAlert: '安全警報',
  Team: '團隊',
  AccessGrant: '存取授權',
  Scope: 'Scope',
  Tenant: '租戶',
  Consumer: 'Consumer',
  DetectionRule: '偵測規則',
  AuditExportJob: '稽核匯出',
  PlatformSettings: '平台設定',
  SecurityEventAlert: '安全告警',
  SecurityAlertSettings: '安全告警設定',
  User: '使用者',
  AuditEntry: '稽核紀錄',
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
