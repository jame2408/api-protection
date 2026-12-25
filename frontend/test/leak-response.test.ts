import { describe, expect, it } from 'vitest'
import { AUDIT_ACTIONS, RESOURCE_TYPES, SECURITY_ALERT_TYPES, SECURITY_EVENT_REASONS, SECURITY_EVENT_TYPES } from '../app/utils/labels'
import { resolveUpstream } from '../server/utils/allowlist'
import { can } from '../shared/utils/roles'
import { checkExpiresAt, checkSettings } from '../shared/utils/validation'

describe('強制登出', () => {
  it('只轉發 POST', () => {
    expect(resolveUpstream('POST', '/admin/users/sign-out', new URLSearchParams())?.path).toBe('/api/v1/admin/users/sign-out')
    expect(resolveUpstream('GET', '/admin/users/sign-out', new URLSearchParams())).toBeNull()
  })

  it.each([
    ['PlatformAdmin', true], ['SecurityAdmin', true], ['TenantAdmin', false], ['Consumer', false],
  ] as const)('%s 可以強制登出：%s', (role, allowed) => {
    expect(can(role, 'signOutUsers')).toBe(allowed)
  })
})

describe('金鑰政策', () => {
  it('只轉發 GET，不帶查詢參數', () => {
    expect(resolveUpstream('GET', '/key-policy', new URLSearchParams('evil=1'))?.path).toBe('/api/v1/key-policy')
    expect(resolveUpstream('PUT', '/key-policy', new URLSearchParams())).toBeNull()
  })
})

describe('pepper 更換進度', () => {
  it('只轉發 GET', () => {
    expect(resolveUpstream('GET', '/admin/pepper-usage', new URLSearchParams())?.path).toBe('/api/v1/admin/pepper-usage')
    expect(resolveUpstream('POST', '/admin/pepper-usage', new URLSearchParams())).toBeNull()
  })
})

describe('新事件與稽核的中文', () => {
  it('都有對照', () => {
    for (const reason of ['signed_out', 'audit', 'export', 'security_events']) {
      expect(SECURITY_EVENT_REASONS[reason], reason).toBeTruthy()
    }
    expect(SECURITY_EVENT_TYPES.AUDIT_ACCESSED).toBeTruthy()
    expect(AUDIT_ACTIONS.USER_SIGNED_OUT).toBeTruthy()
    expect(RESOURCE_TYPES.User).toBeTruthy()
    expect(SECURITY_ALERT_TYPES.REVOKED_TOKEN_USED).toMatchObject({ name: '使用已登出的權杖', eventType: 'TOKEN_REJECTED' })
  })
})

describe('金鑰政策設定的範圍', () => {
  const valid = {
    maxGracePeriodDays: 7, securityEventRetentionDays: 90, auditRetentionDays: 1095,
    managementRequestsPerMinute: 300, heavyOperationsPerMinute: 30, anonymousRequestsPerMinute: 60,
    maxKeyValidityDaysProduction: 365, maxKeyValidityDaysSandbox: 1, keyExpiryNoticeDays: 30, unusedKeyNoticeDays: 90,
  }

  it.each([{}, { keyExpiryNoticeDays: 0 }, { unusedKeyNoticeDays: 0 }, { unusedKeyNoticeDays: 7 }])('%j 可以', (change) => {
    expect(checkSettings({ ...valid, ...change })).toBeNull()
  })

  it.each([
    [{ maxKeyValidityDaysProduction: 366 }, 'Production'],
    [{ maxKeyValidityDaysSandbox: 0 }, 'Sandbox'],
    [{ keyExpiryNoticeDays: 91 }, '到期'],
    [{ keyExpiryNoticeDays: -1 }, '到期'],
    [{ unusedKeyNoticeDays: 6 }, '閒置'],
    [{ unusedKeyNoticeDays: 366 }, '閒置'],
  ])('%j 超出範圍', (change, word) => {
    expect(checkSettings({ ...valid, ...change })).toContain(word)
  })
})

describe('到期時間上限', () => {
  const now = new Date('2026-12-25T00:00:00Z')

  it('超過上限天數就擋，沒指定時以 365 天為限', () => {
    expect(checkExpiresAt('2027-01-24T00:00:00Z', now, 30)).toBeNull()
    expect(checkExpiresAt('2027-01-24T00:01:00Z', now, 30)).toContain('30 天')
    expect(checkExpiresAt('2027-12-25T00:00:00Z', now)).toBeNull()
    expect(checkExpiresAt('2027-12-26T00:00:00Z', now)).toContain('365 天')
  })
})
