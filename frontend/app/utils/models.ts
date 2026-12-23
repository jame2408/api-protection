// API 回應外形（api-spec.md §3；租戶金鑰搜尋依 ADR-034 §2）。
import type { KeyStatus } from '~~/shared/utils/roles'

export interface Paged<T> {
  data: T[]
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
  consumerId?: string
  name: string
  keyPrefix: string
  truncatedKey: string | null
  environment: 'Sandbox' | 'Production'
  scopes: string[]
  lifecycleStatus: KeyStatus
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

/** rawKey 只在建立與輪替回應出現一次。 */
export interface IssuedKey {
  keyId: string
  name: string
  rawKey: string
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
  actor: { type: string, id: string, name: string }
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
