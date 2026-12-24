import { describe, expect, it } from 'vitest'
import { ALLOWED_ROUTES, resolveUpstream } from '../server/utils/allowlist'

const resolve = (method: string, path: string, query = '') =>
  resolveUpstream(method, path, new URLSearchParams(query))?.path ?? null

describe('BFF 允許清單', () => {
  it('轉發清單內的方法與路徑', () => {
    expect(resolve('POST', '/tenants/t1/keys/k1/revoke')).toBe('/api/v1/tenants/t1/keys/k1/revoke')
    expect(resolve('GET', '/scopes')).toBe('/api/v1/scopes')
    expect(resolve('PUT', '/tenants/t1/keys/k1/policy/ip-allowlist')).toBe('/api/v1/tenants/t1/keys/k1/policy/ip-allowlist')
  })

  it('轉發簽章相關的路徑與篩選', () => {
    expect(resolve('PUT', '/admin/scopes/orders%3Aread/signature-requirement'))
      .toBe('/api/v1/admin/scopes/orders%3Aread/signature-requirement')
    expect(resolve('GET', '/tenants/t1/keys', 'credentialType=Signature')).toBe('/api/v1/tenants/t1/keys?credentialType=Signature')
    expect(resolve('GET', '/tenants/t1/consumers/c1/keys', 'credentialType=Bearer'))
      .toBe('/api/v1/tenants/t1/consumers/c1/keys?credentialType=Bearer')
  })

  it('轉發平台設定與安全事件，查詢參數逐一列出', () => {
    expect(resolve('GET', '/admin/settings')).toBe('/api/v1/admin/settings')
    expect(resolve('PUT', '/admin/settings')).toBe('/api/v1/admin/settings')
    const query = 'type=TOKEN_REJECTED&subject=u1&sourceIp=203.0.113.1&tenantId=t1&from=a&to=b&pageSize=20&cursor=c'
    expect(resolve('GET', '/admin/security-events', `${query}&evil=1`)).toBe(`/api/v1/admin/security-events?${query}`)
  })

  it('轉發安全告警，查詢參數逐一列出', () => {
    const query = 'status=Open&type=KEY_GUESSING&pageSize=20&cursor=c'
    expect(resolve('GET', '/admin/security-alerts', `${query}&evil=1`)).toBe(`/api/v1/admin/security-alerts?${query}`)
    expect(resolve('POST', '/admin/security-alerts/a1/acknowledge')).toBe('/api/v1/admin/security-alerts/a1/acknowledge')
    expect(resolve('POST', '/admin/security-alerts/a1/resolve')).toBe('/api/v1/admin/security-alerts/a1/resolve')
    expect(resolve('GET', '/admin/security-alerts/a1/resolve')).toBeNull()
  })

  it('轉發安全告警設定', () => {
    expect(resolve('GET', '/admin/security-alert-settings', 'evil=1')).toBe('/api/v1/admin/security-alert-settings')
    expect(resolve('PUT', '/admin/security-alert-settings')).toBe('/api/v1/admin/security-alert-settings')
    expect(resolve('POST', '/admin/security-alert-settings')).toBeNull()
  })

  it('只帶清單內且有值的查詢參數，並重新編碼', () => {
    expect(resolve('GET', '/tenants/t1/keys', 'name=a%26b&status=&evil=1&pageSize=1'))
      .toBe('/api/v1/tenants/t1/keys?name=a%26b&pageSize=1')
    expect(resolve('POST', '/tenants/t1/keys/k1/revoke', 'reason=x')).toBe('/api/v1/tenants/t1/keys/k1/revoke')
  })

  it.each([
    ['DELETE', '/tenants/t1/keys/k1'],
    ['GET', '/tenants/t1/keys/k1/revoke'],
    ['POST', '/internal/keys/k1/lock'],
    ['POST', '/internal/security/leaked-keys'],
    ['POST', '/validate-key'],
    // 登入紀錄只由伺服器端呼叫。
    ['POST', '/console/sessions'],
    ['GET', '/admin/tenants/'],
    ['GET', '/tenants/../admin/tenants/x'],
    ['GET', '/tenants/%2e%2e/keys'],
    ['GET', '/tenants/t1%2Fkeys%2Fk1/keys'],
    ['GET', '/tenants/t1/keys/a.b'],
    ['GET', '/tenants//keys'],
    ['GET', 'scopes'],
    ['GET', '/openapi/v1.json'],
  ])('拒絕 %s %s', (method, path) => {
    expect(resolve(method, path)).toBeNull()
  })

  it('清單不含任何內部端點', () => {
    expect(ALLOWED_ROUTES.filter(r => r.pattern.includes('internal') || r.pattern.includes('validate'))).toEqual([])
  })
})
