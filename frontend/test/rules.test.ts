import { describe, expect, it } from 'vitest'
import { AUDIT_ACTIONS, EVENT_ROLE_NAMES } from '../app/utils/labels'
import { errorMessage, toApiError } from '../shared/utils/errors'
import { can, keyActions } from '../shared/utils/roles'
import { checkRuleDraft, durationMinutes, toRuleBody, type RuleDraft } from '../shared/utils/rule'
import {
  checkAlertSettings, checkCidrList, checkExpiresAt, checkGraceHours, checkName, checkRateLimit, checkReason, checkScopes, parseCidrList,
} from '../shared/utils/validation'
import { isAllowedOrigin } from '../server/utils/origin'

describe('安全事件的角色名稱', () => {
  it.each([
    ['KeyValidator', '金鑰驗證服務'],
    ['LeakReporter', '洩漏通報服務'],
    ['KeyLocker', '金鑰鎖定服務'],
    ['System', '系統（舊）'],
    ['SecurityAdmin', '安全管理員'],
  ])('%s 顯示為 %s', (role, name) => {
    expect(EVENT_ROLE_NAMES[role]).toBe(name)
  })
})

describe('錯誤對照', () => {
  it('依 errorCode 給中文訊息，未知的子代碼退回通用訊息', () => {
    expect(errorMessage('KEY_NAME_DUPLICATE', 409)).toContain('同名的金鑰')
    expect(errorMessage('CONFLICT', 409)).toContain('重新整理')
    expect(errorMessage('VALIDATION_ERROR:something_new', 400)).toBe(errorMessage('VALIDATION_ERROR'))
    expect(errorMessage('SOMETHING_NEW', 418)).toContain('SOMETHING_NEW')
  })

  it('保留 traceId；沒有本文時由狀態碼推代碼', () => {
    expect(toApiError({ status: 409, data: { errorCode: 'CONFLICT', traceId: 'abc' } }))
      .toEqual({ status: 409, errorCode: 'CONFLICT', traceId: 'abc' })
    expect(toApiError({ status: 401, data: { statusCode: 401, data: { errorCode: 'INVALID_TOKEN', traceId: null } } }))
      .toEqual({ status: 401, errorCode: 'INVALID_TOKEN', traceId: null })
    expect(toApiError({ statusCode: 401 })).toEqual({ status: 401, errorCode: 'UNAUTHORIZED', traceId: null })
  })
})

describe('表單前置檢查', () => {
  it('名稱與原因必填且有上限', () => {
    expect(checkName('  ')).not.toBeNull()
    expect(checkName('a'.repeat(201))).not.toBeNull()
    expect(checkName('訂單服務')).toBeNull()
    expect(checkReason('')).not.toBeNull()
    expect(checkReason('a'.repeat(1001))).not.toBeNull()
    expect(checkReason('外洩')).toBeNull()
  })

  it('scope、到期時間與寬限期', () => {
    expect(checkScopes([])).not.toBeNull()
    expect(checkScopes(['orders:read'])).toBeNull()
    expect(checkExpiresAt('2020-01-01T00:00', new Date('2026-01-01'))).not.toBeNull()
    expect(checkExpiresAt('2027-01-01T00:00', new Date('2026-01-01'))).toBeNull()
    expect(checkGraceHours(0)).not.toBeNull()
    expect(checkGraceHours(1.5)).not.toBeNull()
    expect(checkGraceHours(24)).toBeNull()
  })

  it('CIDR 與限流', () => {
    expect(checkCidrList(parseCidrList('10.0.0.0/8\n192.168.1.1, 2001:db8::/32'))).toBeNull()
    for (const bad of ['0.0.0.0/0', '::/0', '300.1.1.1', '10.0.0.0/33', 'abc']) {
      expect(checkCidrList([bad]), bad).not.toBeNull()
    }
    expect(checkRateLimit({ quotaLimit: 1, rateLimit: 10, burstLimit: 9 })).not.toBeNull()
    expect(checkRateLimit({ quotaLimit: 0, rateLimit: 1, burstLimit: 1 })).not.toBeNull()
    expect(checkRateLimit({ quotaLimit: 100, rateLimit: 10, burstLimit: 10 })).toBeNull()
  })

  it('偵測規則轉成 wire 格式', () => {
    const draft: RuleDraft = {
      name: 'r', metric: 'REQUEST_RATE', windowMinutes: 5, operator: 'GT', thresholdType: 'baseline',
      value: 0, multiplier: 10, baseline: 'P95', action: 'Lock', cooldownMinutes: 10,
    }
    expect(checkRuleDraft(draft)).toBeNull()
    expect(checkRuleDraft({ ...draft, thresholdType: 'static' })).not.toBeNull()
    expect(toRuleBody(draft)).toEqual({
      condition: {
        metric: 'REQUEST_RATE', window: 'PT5M', operator: 'GT',
        threshold: { type: 'baseline', multiplier: 10, baseline: 'P95' },
      },
      action: 'Lock',
      cooldown: 'PT10M',
    })
    expect(durationMinutes('PT1H30M')).toBe(90)
    expect(durationMinutes('P1D')).toBe(1440)
    expect(durationMinutes('P1M')).toBeNull()
  })
})

describe('安全告警設定', () => {
  const rule = { threshold: 1, windowMinutes: 1 }
  const check = (cooldownMinutes: number, change: Partial<typeof rule> = {}) =>
    checkAlertSettings({ cooldownMinutes, rules: [{ ...rule, ...change }] })

  it('範圍內通過', () => {
    expect(check(5)).toBeNull()
    expect(check(1440, { threshold: 100000, windowMinutes: 1440 })).toBeNull()
  })

  it('超出範圍、小數與空值擋下', () => {
    for (const cooldown of [4, 1441, 10.5]) expect(check(cooldown), String(cooldown)).toContain('冷卻時間')
    for (const threshold of [0, 100001, 1.5, '' as unknown as number]) {
      expect(check(60, { threshold }), String(threshold)).toContain('門檻')
    }
    for (const windowMinutes of [0, 1441]) expect(check(60, { windowMinutes }), String(windowMinutes)).toContain('時間範圍')
  })
})

describe('角色可見性', () => {
  it('安全告警只給平台層級', () => {
    for (const role of ['PlatformAdmin', 'SecurityAdmin'] as const) expect(can(role, 'viewSecurityAlerts'), role).toBe(true)
    for (const role of ['TenantAdmin', 'Consumer'] as const) expect(can(role, 'viewSecurityAlerts'), role).toBe(false)
  })

  it('安全告警的稽核動作有中文名稱', () => {
    for (const action of ['SECURITY_ALERT_SETTINGS_CHANGED', 'SECURITY_ALERT_ACKNOWLEDGED', 'SECURITY_ALERT_RESOLVED']) {
      expect(AUDIT_ACTIONS[action], action).toContain('安全告警')
    }
  })

  it('資安層級的暫停，租戶管理員不能恢復', () => {
    expect(keyActions('TenantAdmin', 'Suspended', true)).toEqual(['revoke'])
    expect(keyActions('TenantAdmin', 'Suspended', false)).toEqual(['resume', 'revoke'])
    for (const role of ['SecurityAdmin', 'PlatformAdmin'] as const) {
      expect(keyActions(role, 'Suspended', true), role).toEqual(['resume', 'revoke'])
      // 租戶自己暫停的可以再按暫停，升級為資安層級。
      expect(keyActions(role, 'Suspended', false), role).toEqual(['suspend', 'resume', 'revoke'])
    }
    expect(errorMessage('RESUME_REQUIRES_SECURITY_ADMIN', 403)).toContain('安全管理員')
  })

  it('依狀態與角色列出金鑰操作', () => {
    expect(keyActions('TenantAdmin', 'Active')).toEqual(['rotate', 'suspend', 'revoke'])
    expect(keyActions('Consumer', 'Active')).toEqual(['rotate'])
    expect(keyActions('SecurityAdmin', 'Locked')).toEqual(['unlock', 'revoke'])
    expect(keyActions('TenantAdmin', 'Locked')).toEqual(['revoke'])
    expect(keyActions('PlatformAdmin', 'Revoked')).toEqual([])
    // 輪替中也能暫停（恢復後回到輪替中）。
    expect(keyActions('TenantAdmin', 'Rotating')).toEqual(['suspend', 'revoke'])
    expect(keyActions('Consumer', 'Rotating')).toEqual([])
    expect(can('SecurityAdmin', 'viewKey')).toBe(true)
    expect(can('SecurityAdmin', 'viewConsumers')).toBe(true)
    for (const manage of ['manageConsumers', 'createKey', 'rotateKey', 'editPolicy'] as const) {
      expect(can('SecurityAdmin', manage), manage).toBe(false)
    }
    expect(can('Consumer', 'editPolicy')).toBe(true)
    expect(can('Consumer', 'viewConsumers')).toBe(false)
    expect(can(undefined, 'viewAudit')).toBe(false)
  })
})

describe('Origin 檢查', () => {
  it('讀取放行，狀態變更要求同主機', () => {
    expect(isAllowedOrigin('GET', undefined, 'admin.example.test')).toBe(true)
    expect(isAllowedOrigin('POST', 'https://admin.example.test', 'admin.example.test', 'same-origin')).toBe(true)
    expect(isAllowedOrigin('POST', 'https://evil.example.test', 'admin.example.test')).toBe(false)
    expect(isAllowedOrigin('POST', undefined, 'admin.example.test')).toBe(false)
    expect(isAllowedOrigin('PUT', 'null', 'admin.example.test')).toBe(false)
    expect(isAllowedOrigin('POST', 'https://admin.example.test', 'admin.example.test', 'same-site')).toBe(false)
  })
})

describe('寬限期上限', () => {
  it('依平台設定的天數限制', () => {
    expect(checkGraceHours(168, 7)).toBeNull()
    expect(checkGraceHours(169, 7)).toBe('寬限期須為 1 到 168 之間的整數小時（平台上限 7 天）。')
  })

  it('取不到設定時不預先限制，只擋 API 一定拒絕的值', () => {
    expect(checkGraceHours(8760)).toBeNull()
    expect(checkGraceHours(8761)).not.toBeNull()
    expect(checkGraceHours(0)).not.toBeNull()
  })
})
