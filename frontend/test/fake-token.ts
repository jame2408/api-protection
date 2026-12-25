// 測試用的假 token：簽章段是明顯的假字串，任何真實 API 都不會接受。
export function fakeToken(claims: Record<string, unknown> = {}): string {
  const encode = (value: unknown) => Buffer.from(JSON.stringify(value)).toString('base64url')
  const payload = {
    // 登出會作廢 token；同一秒內簽出的兩個不能是同一個。
    jti: crypto.randomUUID(),
    sub: 'fake-user',
    role: 'TenantAdmin',
    tenantId: 'fake-tenant',
    iat: Math.floor(Date.now() / 1000),
    exp: Math.floor(Date.now() / 1000) + 3600,
    ...claims,
  }
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(payload)}.FAKE-SIGNATURE-NOT-A-REAL-TOKEN`
}
