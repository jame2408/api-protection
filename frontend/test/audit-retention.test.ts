import { describe, expect, it } from 'vitest'
import { AUDIT_ACTIONS, RESOURCE_TYPES } from '../app/utils/labels'
import { errorMessage, toApiError } from '../shared/utils/errors'
import { checkSettings } from '../shared/utils/validation'

const valid = {
  maxGracePeriodDays: 7, securityEventRetentionDays: 185, auditRetentionDays: 1095,
  maxKeyValidityDaysProduction: 365, maxKeyValidityDaysSandbox: 365, keyExpiryNoticeDays: 30, unusedKeyNoticeDays: 90,
  managementRequestsPerMinute: 300, heavyOperationsPerMinute: 30, anonymousRequestsPerMinute: 60,
}

describe('稽核保留天數', () => {
  it.each([365, 3650])('接受 %i', (auditRetentionDays) => {
    expect(checkSettings({ ...valid, auditRetentionDays })).toBeNull()
  })

  it.each([364, 3651, 400.5, '' as unknown as number])('拒絕 %j', (auditRetentionDays) => {
    expect(checkSettings({ ...valid, auditRetentionDays })).toContain('365 到 3650')
  })

  it('縮短被拒時帶出會刪除的筆數', () => {
    const data = { errorCode: 'AUDIT_RETENTION_SHORTENED', affectedAuditEntries: 100000, affectedAuditEntriesCapped: true }

    expect(toApiError({ status: 409, data }).auditDeletion).toEqual({ entries: 100000, capped: true })
    expect(errorMessage('AUDIT_RETENTION_SHORTENED', 409)).toContain('稽核')
  })

  it('清除紀錄有中文', () => {
    expect(AUDIT_ACTIONS.AUDIT_PURGED).toBeTruthy()
    expect(RESOURCE_TYPES.AuditEntry).toBeTruthy()
  })
})
