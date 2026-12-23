import { describe, expect, it } from 'vitest'
import { AUDIT_ACTIONS, GRANT_STATUS, RESOURCE_TYPES } from '../app/utils/labels'
import { resolveUpstream } from '../server/utils/allowlist'
import { errorMessage, toApiError } from '../shared/utils/errors'
import { diffScopes, grantActions, usableGrants } from '../shared/utils/grant'
import { can } from '../shared/utils/roles'
import { checkJustification, checkScopeName, checkSubjects, parseSubjects } from '../shared/utils/validation'

const resolve = (method: string, path: string, query = '') =>
  resolveUpstream(method, path, new URLSearchParams(query))?.path ?? null

const T = '/tenants/t1'

describe('Team Access 的 BFF 允許清單', () => {
  it.each([
    ['POST', `${T}/teams`],
    ['GET', `${T}/teams`],
    ['GET', `${T}/teams/team1`],
    ['PUT', `${T}/teams/team1/admins`],
    ['POST', `${T}/teams/team1/scopes`],
    ['GET', `${T}/teams/team1/scopes`],
    ['POST', `${T}/teams/team1/access-requests`],
    ['GET', `${T}/access-grants`],
    ['GET', `${T}/access-grants/g1`],
    ...['approve', 'reject', 'amend', 'approve-amendment', 'reject-amendment', 'revoke']
      .map(action => ['POST', `${T}/access-grants/g1/${action}`]),
  ])('轉發 %s %s', (method, path) => {
    expect(resolve(method!, path!)).toBe(`/api/v1${path}`)
  })

  it('授權列表只帶三個篩選與分頁參數', () => {
    expect(resolve('GET', `${T}/access-grants`, 'providerTeamId=a&consumerTeamId=b&status=Active&pageSize=10&x=1'))
      .toBe(`/api/v1${T}/access-grants?providerTeamId=a&consumerTeamId=b&status=Active&pageSize=10`)
  })

  it('scope 參數：解碼後比對，再編碼轉發', () => {
    expect(resolve('PUT', '/admin/scopes/orders.v2%3Aread_all/owner')).toBe('/api/v1/admin/scopes/orders.v2%3Aread_all/owner')
    expect(resolve('PUT', '/admin/scopes/a-b:c/owner')).toBe('/api/v1/admin/scopes/a-b%3Ac/owner')
    expect(resolve('PUT', `/admin/scopes/${'a'.repeat(198)}%3Ab/owner`)).not.toBeNull()
  })

  it.each([
    'orders', 'orders:read:all', 'Orders:read', 'orders:', ':read', 'a%2Fb:c', 'a:b%2F..', '%2e%2e', 'a%253Ab',
    'a%20b:c', 'a:b%00', 'a%3', `${'a'.repeat(199)}:b`,
  ])('拒絕 scope %s', (scope) => {
    expect(resolve('PUT', `/admin/scopes/${scope}/owner`)).toBeNull()
  })

  it('其他參數的樣式沒有放寬', () => {
    expect(resolve('GET', `${T}/teams/a:b`)).toBeNull()
    expect(resolve('GET', `${T}/access-grants/a.b`)).toBeNull()
    expect(resolve('GET', `${T}/teams/a%3Ab`)).toBeNull()
  })
})

describe('scope 管理', () => {
  it('列表只帶 status、owned、name 與分頁參數', () => {
    expect(resolve('GET', '/admin/scopes', 'status=Pending&owned=false&name=a&pageSize=10&cursor=c&x=1'))
      .toBe('/api/v1/admin/scopes?status=Pending&owned=false&name=a&pageSize=10&cursor=c')
  })

  it.each(['approve', 'reject'])('轉發 %s', (action) => {
    expect(resolve('POST', `/admin/scopes/orders%3Aread/${action}`)).toBe(`/api/v1/admin/scopes/orders%3Aread/${action}`)
    expect(resolve('POST', `/admin/scopes/orders/${action}`)).toBeNull()
  })

  it('稽核動作、資源與錯誤碼有中文', () => {
    for (const action of ['SCOPE_APPROVED', 'SCOPE_REJECTED', 'SCOPE_OWNER_CHANGED']) {
      expect(AUDIT_ACTIONS[action], action).toBeTruthy()
    }
    expect(RESOURCE_TYPES.Scope).toBeTruthy()
    for (const code of ['SCOPE_IN_USE', 'SCOPE_IN_ACTIVE_GRANT']) {
      expect(errorMessage(code, 409)).not.toBe(errorMessage('CONFLICT', 409))
    }
  })

  it('SCOPE_IN_USE 的受影響數量由 problem 擴充欄位取出', () => {
    const problem = { errorCode: 'SCOPE_IN_USE', traceId: 't', affectedKeys: 3, affectedTenants: 2 }

    expect(toApiError({ status: 409, data: problem }).affected).toEqual({ keys: 3, tenants: 2 })
    expect(toApiError({ status: 409, data: { errorCode: 'CONFLICT' } }).affected).toBeUndefined()
  })
})

describe('Team Access 的顯示對照', () => {
  it('十個稽核動作與兩種資源都有中文', () => {
    for (const action of [
      'TEAM_REGISTERED', 'TEAM_ADMINS_CHANGED', 'TEAM_SCOPE_REGISTERED', 'ACCESS_REQUESTED', 'ACCESS_APPROVED',
      'ACCESS_REJECTED', 'ACCESS_GRANT_AMENDMENT_REQUESTED', 'ACCESS_GRANT_AMENDED',
      'ACCESS_GRANT_AMENDMENT_REJECTED', 'ACCESS_GRANT_REVOKED',
    ]) expect(AUDIT_ACTIONS[action], action).toBeTruthy()
    expect(RESOURCE_TYPES.Team).toBeTruthy()
    expect(RESOURCE_TYPES.AccessGrant).toBeTruthy()
    expect(Object.keys(GRANT_STATUS)).toEqual(['Requested', 'Active', 'Rejected', 'Revoked'])
  })

  it.each([
    'TEAM_NAME_DUPLICATE', 'TEAM_CONSUMER_ALREADY_LINKED', 'SCOPE_NAME_DUPLICATE', 'SCOPE_ALREADY_OWNED',
    'SCOPE_NOT_OWNED_BY_PROVIDER', 'ACCESS_GRANT_ALREADY_EXISTS', 'GRANT_NOT_FOUND', 'GRANT_NOT_ACTIVE',
    'SCOPE_NOT_GRANTED', 'VALIDATION_ERROR:scopes_unchanged', 'VALIDATION_ERROR:justification_empty',
    'VALIDATION_ERROR:justification_too_long', 'VALIDATION_ERROR:self_request', 'VALIDATION_ERROR:admins_empty',
    'VALIDATION_ERROR:admins_too_many', 'VALIDATION_ERROR:admin_invalid', 'VALIDATION_ERROR:scope_name_invalid',
  ])('%s 有專屬訊息', (code) => {
    const message = errorMessage(code, 409)
    expect(message).not.toContain(code)
    expect(message).not.toBe(errorMessage('CONFLICT', 409))
    expect(message).not.toBe(errorMessage('VALIDATION_ERROR'))
  })
})

describe('Team Access 的表單前置檢查', () => {
  it('管理者名單：逐行拆分、去重，至少一人、最多 50 人', () => {
    expect(parseSubjects(' alice \n\nbob\r\nalice\n')).toEqual(['alice', 'bob'])
    expect(checkSubjects([])).not.toBeNull()
    expect(checkSubjects(['a'.repeat(201)])).not.toBeNull()
    expect(checkSubjects(Array.from({ length: 51 }, (_, i) => `u${i}`))).not.toBeNull()
    expect(checkSubjects(['auth0|abc def'])).toBeNull()
  })

  it('scope 名稱與申請理由', () => {
    expect(checkScopeName('orders:read')).toBeNull()
    for (const bad of ['orders', 'Orders:read', 'a:b:c', `${'a'.repeat(199)}:b`]) expect(checkScopeName(bad)).not.toBeNull()
    expect(checkJustification('  ')).not.toBeNull()
    expect(checkJustification('a'.repeat(1001))).not.toBeNull()
    expect(checkJustification('結帳需要')).toBeNull()
  })
})

describe('授權的可見操作', () => {
  const grant = (status: 'Requested' | 'Active' | 'Rejected' | 'Revoked', extra = {}) =>
    ({ status, pendingScopes: null, isProviderAdmin: false, isConsumerAdmin: false, ...extra })
  const provider = { isProviderAdmin: true }
  const consumer = { isConsumerAdmin: true }

  it('提供方管理者審核，使用方管理者申請修改', () => {
    expect(grantActions('Consumer', grant('Requested', provider))).toEqual(['approve', 'reject'])
    expect(grantActions('Consumer', grant('Requested', consumer))).toEqual([])
    expect(grantActions('Consumer', grant('Active', consumer))).toEqual(['amend'])
    expect(grantActions('TenantAdmin', grant('Active', provider))).toEqual(['revoke'])
    expect(grantActions('Consumer', grant('Active', { ...provider, pendingScopes: ['a:b'] })))
      .toEqual(['approveAmendment', 'rejectAmendment', 'revoke'])
    expect(grantActions('Consumer', grant('Active', { ...consumer, pendingScopes: ['a:b'] }))).toEqual([])
  })

  it('安全與平台管理員不在名單也能收回，但不能代替團隊核准', () => {
    expect(grantActions('SecurityAdmin', grant('Active'))).toEqual(['revoke'])
    expect(grantActions('PlatformAdmin', grant('Active'))).toEqual(['revoke'])
    expect(grantActions('PlatformAdmin', grant('Requested'))).toEqual([])
    expect(grantActions('SecurityAdmin', grant('Requested', provider))).toEqual([])
    expect(grantActions('TenantAdmin', grant('Active'))).toEqual([])
  })

  it('終態沒有任何操作', () => {
    for (const status of ['Rejected', 'Revoked'] as const) {
      expect(grantActions('PlatformAdmin', grant(status, { ...provider, ...consumer }))).toEqual([])
    }
  })

  it('角色權限', () => {
    expect(can('TenantAdmin', 'manageTeams')).toBe(true)
    expect(can('Consumer', 'manageTeams')).toBe(false)
    expect(can('PlatformAdmin', 'manageScopes')).toBe(true)
    expect(can('SecurityAdmin', 'viewScopes')).toBe(true)
    expect(can('SecurityAdmin', 'manageScopes')).toBe(false)
    expect(can('TenantAdmin', 'viewScopes')).toBe(false)
    expect(can('SecurityAdmin', 'actForTeam')).toBe(false)
  })
})

describe('金鑰與授權', () => {
  const grants = [
    { grantId: 'g1', consumerId: 'c1', status: 'Active' as const, scopes: ['a:read', 'a:write'] },
    { grantId: 'g2', consumerId: 'c1', status: 'Revoked' as const, scopes: ['a:read'] },
    { grantId: 'g3', consumerId: 'c2', status: 'Active' as const, scopes: ['a:read'] },
    { grantId: 'g4', consumerId: 'c1', status: 'Active' as const, scopes: ['b:read'] },
  ]

  it('只列本 Consumer 生效中、且涵蓋所需 scope 的授權', () => {
    expect(usableGrants(grants, 'c1').map(g => g.grantId)).toEqual(['g1', 'g4'])
    expect(usableGrants(grants, 'c1', ['a:read']).map(g => g.grantId)).toEqual(['g1'])
    expect(usableGrants(grants, '')).toEqual([])
  })

  it('待審修改的增減對照', () => {
    expect(diffScopes(['a:r', 'b:r'], ['b:r', 'c:r'])).toEqual({ added: ['c:r'], removed: ['a:r'], kept: ['b:r'] })
  })
})
