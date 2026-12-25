// 只放設定的讀取與檢查，啟動檢查與登入流程共用。

interface RawConfig {
  cookieSecure: unknown
  appOrigin: unknown
  oidc: { issuer: unknown, clientId: unknown, clientSecret: unknown, maxAgeSeconds: unknown }
}

/** 有設定 issuer 就是 OIDC 模式，貼 token 登入停用。 */
export function oidcEnabled(config: { oidc: { issuer: unknown } }): boolean {
  return Boolean(config.oidc.issuer)
}

/** 回傳問題清單；只列變數名稱，不含值。 */
export function oidcProblems(config: RawConfig): string[] {
  const issuer = String(config.oidc.issuer ?? '')
  const hasClient = Boolean(config.oidc.clientId || config.oidc.clientSecret)
  // 漏了 issuer 不能靜默退回貼 token 登入。
  if (!issuer) return hasClient ? ['NUXT_OIDC_ISSUER 未設定，但設了 OIDC client'] : []

  const problems: string[] = []
  // 與 session cookie 的開關一致：只有純 HTTP 的本機測試接受 http。
  const scheme = String(config.cookieSecure) === 'false' ? /^https?:$/ : /^https:$/
  if (!scheme.test(parse(issuer)?.protocol ?? '')) problems.push('NUXT_OIDC_ISSUER 必須是 https URL')
  if (!config.oidc.clientId) problems.push('NUXT_OIDC_CLIENT_ID 未設定')
  if (!config.oidc.clientSecret) problems.push('NUXT_OIDC_CLIENT_SECRET 未設定')

  const maxAge = Number(config.oidc.maxAgeSeconds)
  if (!Number.isInteger(maxAge) || maxAge < 900 || maxAge > 86_400) {
    problems.push('NUXT_OIDC_MAX_AGE_SECONDS 必須是 900 到 86400 之間的整數秒')
  }

  const origin = String(config.appOrigin ?? '')
  if (!/^https?:\/\//.test(origin) || parse(origin)?.origin !== origin) {
    problems.push('NUXT_APP_ORIGIN 必須是對外的 origin（例如 https://admin.example.com，不含路徑與結尾斜線）')
  }
  return problems
}

function parse(value: string): URL | null {
  return URL.canParse(value) ? new URL(value) : null
}
