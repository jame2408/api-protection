import { describe, expect, it } from 'vitest'
import { forwardedFor } from '../server/utils/forwarded'

describe('X-Forwarded-For', () => {
  it('沒有既有值時帶 socket 對端位址', () => {
    expect(forwardedFor(undefined, '203.0.113.7')).toBe('203.0.113.7')
  })

  it('接在既有值後面，不改寫也不採信既有值', () => {
    expect(forwardedFor('198.51.100.1, 198.51.100.2', '203.0.113.7')).toBe('198.51.100.1, 198.51.100.2, 203.0.113.7')
  })

  it('IPv4-mapped IPv6 轉回 IPv4，其他 IPv6 保留', () => {
    expect(forwardedFor(undefined, '::ffff:203.0.113.7')).toBe('203.0.113.7')
    expect(forwardedFor(undefined, '::FFFF:203.0.113.7')).toBe('203.0.113.7')
    expect(forwardedFor(undefined, '2001:db8::1')).toBe('2001:db8::1')
  })

  it('取不到對端位址時整個不帶，免得用戶端自填的值被當成最後一跳', () => {
    expect(forwardedFor('198.51.100.1', undefined)).toBeUndefined()
  })
})
