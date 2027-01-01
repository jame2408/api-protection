// API 回應外形（api-spec.md §3；租戶金鑰搜尋依 ADR-034 §2）。
import type { GrantStatus } from '~~/shared/utils/grant'
import type { KeyStatus } from '~~/shared/utils/roles'

export interface CursorPage<T> {
  data: T[]
  pagination: { nextCursor: string | null, hasMore: boolean, totalCount?: number }
}

/** 大部分列表都帶總數；安全事件不算。 */
export interface Paged<T> extends CursorPage<T> {
  pagination: { nextCursor: string | null, hasMore: boolean, totalCount: number }
}

export interface Tenant {
  tenantId: string
  name: string
  status: 'Active' | 'Suspended'
  createdAt?: string
}

export interface Consumer {
  consumerId: string
  tenantId: string
  name: string
  description: string | null
  createdAt: string
}

export interface KeySummary {
  keyId: string
  grantId: string | null
  consumerId?: string
  name: string
  credentialType: CredentialType
  algorithm: string | null
  publicKeyThumbprint: string | null
  /** 簽章金鑰沒有 bearer 祕密，keyPrefix 與 truncatedKey 為 null。 */
  keyPrefix: string | null
  truncatedKey: string | null
  environment: 'Sandbox' | 'Production'
  scopes: string[]
  lifecycleStatus: KeyStatus
  /** 只在 Suspended 時可能為 true。 */
  suspendedBySecurity: boolean
  createdAt: string
  expiresAt: string
  lastUsedAt: string | null
}

export interface KeyDetail extends KeySummary {
  consumerId: string
  tenantId: string
  policyId: string
  successorKeyId: string | null
  predecessorKeyId: string | null
  graceDeadline: string | null
}

export type CredentialType = 'Bearer' | 'Signature'

/** Bearer 回 rawKey（只在建立與輪替回應出現一次）；簽章金鑰回公鑰指紋。 */
export interface IssuedKey {
  keyId: string
  name: string
  rawKey?: string
  algorithm?: string
  publicKeyThumbprint?: string
}

/** 可選用的 scope（GET /scopes）。 */
export interface ScopeOption {
  name: string
  requiresSignature: boolean
}

export interface Policy {
  policyId: string
  keyId: string
  ipAllowlist: string[]
  rateLimitConfig: { quotaLimit: number, quotaPeriod: string, rateLimit: number, burstLimit: number }
}

export interface Alert {
  alertId: string
  ruleName: string
  keyId: string
  severity: string
  status: string
  detectedAt: string
  details: { metric: string, threshold: number, actual: number, window: string }
}

export interface RuleCondition {
  metric: string
  window: string
  operator: 'GT' | 'GTE'
  threshold: { type: 'static', value: number } | { type: 'baseline', multiplier: number, baseline: string }
}

export interface DetectionRule {
  ruleId: string
  name: string
  condition: RuleCondition
  action: 'Lock' | 'Notify'
  cooldown: string
  isActive: boolean
  createdAt: string
}

export interface AuditEntry {
  eventId: string
  actor: { type: string, id: string, name: string, agent?: string }
  action: string
  resourceType: string
  resourceId: string
  snapshotBefore: unknown
  snapshotAfter: unknown
  reason: string | null
  context: { sourceIp: string | null, userAgent: string | null, requestId: string | null } | null
  correlationId: string | null
  occurredAt: string
}

export interface AuditExport {
  exportId: string
  status: string
  estimatedCompletionAt?: string
  failureReason?: string
}

export interface PlatformSettings {
  maxGracePeriodDays: number
  suspendedTenantBlocksKeys: boolean
  securityEventRetentionDays: number
  auditRetentionDays: number
  maxKeyValidityDaysProduction: number
  maxKeyValidityDaysSandbox: number
  /** 0 代表關閉。 */
  keyExpiryNoticeDays: number
  unusedKeyNoticeDays: number
  suspendUnusedKeys: boolean
  /** 管理 API 限速：每分鐘次數，各 API 副本分開計數。 */
  managementRequestsPerMinute: number
  heavyOperationsPerMinute: number
  anonymousRequestsPerMinute: number
  /** 並行控制用；儲存時原樣帶回。 */
  version: string
  updatedAt: string | null
  updatedBy: string | null
}

/** 新建金鑰的效期上限（GET /key-policy）。 */
export interface KeyPolicy {
  maxValidityDays: { production: number, sandbox: number }
}

/** 仍停在舊 pepper 的金鑰（GET /admin/pepper-usage）。 */
export interface PepperUsage {
  previousPepperConfigured: boolean
  keysNotOnCurrentPepper: number
  tenants: { tenantId: string, keys: number }[]
}

export interface SignedOutUser {
  subject: string
  revokedBefore: string
}

export type SecurityAlertAction = 'acknowledge' | 'resolve'

export interface SecurityAlert {
  alertId: string
  type: string
  severity: string
  status: 'Open' | 'Acknowledged' | 'Resolved'
  targetKind: 'SourceIp' | 'Subject' | 'Key'
  /** null 代表來源過於分散或不明。 */
  target: string | null
  tenantId: string | null
  count: number
  threshold: number
  windowMinutes: number
  firstSeenAt: string
  lastSeenAt: string
  raisedAt: string
  lastNotifiedAt: string | null
  acknowledgedBy: string | null
  acknowledgedAt: string | null
  resolvedBy: string | null
  resolvedAt: string | null
  resolution: string | null
}

export interface AlertSettings {
  cooldownMinutes: number
  rules: { type: string, enabled: boolean, threshold: number, windowMinutes: number }[]
  version: string
  updatedAt: string | null
  updatedBy: string | null
}

export interface SecurityEvent {
  eventId: string
  type: string
  reason: string | null
  count: number
  firstSeenAt: string
  lastSeenAt: string
  sourceIp: string | null
  subject: string | null
  role: string | null
  tenantId: string | null
  targetTenantId: string | null
  keyId: string | null
  method: string | null
  route: string | null
  userAgent: string | null
  agent: string | null
}

/** 看不到的欄位為 null（team-access.md §6）。 */
export interface Team {
  teamId: string
  tenantId: string
  name: string
  consumerId: string | null
  adminSubjects: string[] | null
  isAdmin: boolean
  createdAt: string
}

export type ScopeStatus = 'Pending' | 'Approved' | 'Disabled'

export interface TeamScope {
  name: string
  status: ScopeStatus
  requiresSignature: boolean
}

/** 待核可的 scope 還不能用於授權。 */
export const approvedNames = (scopes: TeamScope[]) => scopes.filter(s => s.status === 'Approved').map(s => s.name)

/** 平台管理用的登錄表列；無主時擁有者欄位為 null。 */
export interface AdminScope extends TeamScope {
  ownerTeamId: string | null
  ownerTeamName: string | null
  ownerTenantId: string | null
  createdAt: string | null
}

export interface AccessGrant {
  grantId: string
  providerTeamId: string
  providerTeamName: string
  consumerTeamId: string
  consumerTeamName: string
  consumerId: string
  scopes: string[]
  pendingScopes: string[] | null
  status: GrantStatus
  justification: string
  decisionReason: string | null
  isProviderAdmin: boolean
  isConsumerAdmin: boolean
  createdAt: string
  updatedAt: string
}

/** 列表上辨認金鑰用的識別。 */
export function keyIdentity(key: Pick<KeySummary, 'credentialType' | 'publicKeyThumbprint' | 'keyPrefix' | 'truncatedKey'>): string {
  return key.credentialType === 'Signature'
    ? `公鑰指紋 ${key.publicKeyThumbprint}`
    : `${key.keyPrefix} ${key.truncatedKey ?? ''}`
}
