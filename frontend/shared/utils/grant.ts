// 存取授權的介面判斷（team-access.md §2）。只決定顯示什麼；授權一律由 API 判定。
import { can, type Role } from './roles'

export type GrantStatus = 'Requested' | 'Active' | 'Rejected' | 'Revoked'
export type GrantAction = 'approve' | 'reject' | 'amend' | 'approveAmendment' | 'rejectAmendment' | 'revoke'

export interface GrantState {
  status: GrantStatus
  pendingScopes: readonly string[] | null
  isProviderAdmin: boolean
  isConsumerAdmin: boolean
}

export function grantActions(role: Role | undefined, grant: GrantState): GrantAction[] {
  const member = can(role, 'actForTeam')
  const provider = member && grant.isProviderAdmin
  const actions: GrantAction[] = []

  if (grant.status === 'Requested' && provider) actions.push('approve', 'reject')
  if (grant.status === 'Active') {
    if (grant.pendingScopes === null && member && grant.isConsumerAdmin) actions.push('amend')
    if (grant.pendingScopes !== null && provider) actions.push('approveAmendment', 'rejectAmendment')
    if (provider || can(role, 'revokeAnyGrant')) actions.push('revoke')
  }
  return actions
}

/** 這個 Consumer 能用來發金鑰的授權；required 是金鑰必須全數涵蓋的 scope。 */
export function usableGrants<T extends { consumerId: string, status: GrantStatus, scopes: readonly string[] }>(
  grants: readonly T[], consumerId: string, required: readonly string[] = [],
): T[] {
  return grants.filter(g => g.status === 'Active' && g.consumerId === consumerId
    && required.every(s => g.scopes.includes(s)))
}

export function diffScopes(current: readonly string[], pending: readonly string[]) {
  return {
    added: pending.filter(s => !current.includes(s)),
    removed: current.filter(s => !pending.includes(s)),
    kept: current.filter(s => pending.includes(s)),
  }
}
