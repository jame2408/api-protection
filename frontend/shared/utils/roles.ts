// 只用來決定介面顯示什麼；授權一律由 API 判定。
export const HUMAN_ROLES = ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin', 'Consumer'] as const

export type Role = (typeof HUMAN_ROLES)[number]

/** 程式使用的角色，不能登入介面。 */
export const MACHINE_ROLES = ['KeyValidator', 'LeakReporter', 'KeyLocker', 'System'] as const

export interface SessionUser {
  sub: string
  name: string
  role: Role
  tenantId: string | null
  consumerId: string | null
  /** 到期時間（Unix 秒）。 */
  exp: number
}

const PERMISSIONS = {
  manageTenants: ['PlatformAdmin'],
  switchTenant: ['PlatformAdmin', 'SecurityAdmin'],
  viewConsumers: ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin'],
  manageConsumers: ['PlatformAdmin', 'TenantAdmin'],
  searchTenantKeys: ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin'],
  viewKey: ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin', 'Consumer'],
  editPolicy: ['PlatformAdmin', 'TenantAdmin', 'Consumer'],
  createKey: ['PlatformAdmin', 'TenantAdmin', 'Consumer'],
  rotateKey: ['PlatformAdmin', 'TenantAdmin', 'Consumer'],
  suspendKey: ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin'],
  revokeKey: ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin'],
  unlockKey: ['PlatformAdmin', 'SecurityAdmin'],
  // 資安層級的暫停，只有同層級能解除。
  securitySuspendKey: ['PlatformAdmin', 'SecurityAdmin'],
  viewAlerts: ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin'],
  handleAlerts: ['PlatformAdmin', 'SecurityAdmin'],
  manageRules: ['PlatformAdmin', 'SecurityAdmin'],
  viewAudit: ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin'],
  viewTeams: ['PlatformAdmin', 'SecurityAdmin', 'TenantAdmin', 'Consumer'],
  manageTeams: ['PlatformAdmin', 'TenantAdmin'],
  // 需要同時是團隊管理者的操作；SecurityAdmin 只能看與收回。
  actForTeam: ['PlatformAdmin', 'TenantAdmin', 'Consumer'],
  revokeAnyGrant: ['PlatformAdmin', 'SecurityAdmin'],
  viewScopes: ['PlatformAdmin', 'SecurityAdmin'],
  manageScopes: ['PlatformAdmin'],
  viewSettings: ['PlatformAdmin', 'SecurityAdmin'],
  manageSettings: ['PlatformAdmin'],
  viewSecurityEvents: ['PlatformAdmin', 'SecurityAdmin'],
  // 看得到就能確認與結案。
  viewSecurityAlerts: ['PlatformAdmin', 'SecurityAdmin'],
  signOutUsers: ['PlatformAdmin', 'SecurityAdmin'],
} satisfies Record<string, Role[]>

export type Permission = keyof typeof PERMISSIONS

export function can(role: Role | undefined, permission: Permission): boolean {
  return role !== undefined && (PERMISSIONS[permission] as Role[]).includes(role)
}

export type KeyStatus = 'Active' | 'Rotating' | 'Locked' | 'Suspended' | 'Expired' | 'Revoked'
export type KeyAction = 'rotate' | 'suspend' | 'resume' | 'unlock' | 'revoke'

const KEY_ACTIONS: Record<KeyAction, { permission: Permission, from: KeyStatus[] }> = {
  rotate: { permission: 'rotateKey', from: ['Active'] },
  suspend: { permission: 'suspendKey', from: ['Active', 'Rotating'] },
  resume: { permission: 'suspendKey', from: ['Suspended'] },
  unlock: { permission: 'unlockKey', from: ['Locked'] },
  revoke: { permission: 'revokeKey', from: ['Active', 'Rotating', 'Locked', 'Suspended'] },
}

export function keyActions(role: Role | undefined, status: KeyStatus, suspendedBySecurity = false): KeyAction[] {
  const security = can(role, 'securitySuspendKey')
  return (Object.keys(KEY_ACTIONS) as KeyAction[]).filter((action) => {
    const rule = KEY_ACTIONS[action]
    if (!can(role, rule.permission)) return false
    if (status === 'Suspended') {
      // 租戶暫停的金鑰，資安層級可以再暫停一次來升級。
      if (action === 'suspend') return security && !suspendedBySecurity
      if (action === 'resume') return security || !suspendedBySecurity
    }
    return rule.from.includes(status)
  })
}
