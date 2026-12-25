// 連線是否加密的啟動檢查；只列變數名稱，不含值。

const LOCAL_HOST = /^(localhost|.+\.localhost|127(\.\d+){3}|\[::1\])$/

/** 對本機以外的位址走明文 HTTP。 */
function isRemoteHttp(value: string): boolean {
  if (!URL.canParse(value)) return false
  const { protocol, hostname } = new URL(value)
  return protocol === 'http:' && !LOCAL_HOST.test(hostname)
}

export function transportCheck(config: {
  apiBaseUrl: string
  cookieSecure: unknown
  appOrigin: unknown
  internalTrafficEncrypted?: unknown
}) {
  const problems: string[] = []
  const warnings: string[] = []
  const secure = String(config.cookieSecure) !== 'false'

  // 與 API 的 Security__InternalTrafficEncrypted 同一件事：由 service mesh 加密時不用警告。
  if (isRemoteHttp(config.apiBaseUrl) && String(config.internalTrafficEncrypted) !== 'true') {
    warnings.push('NUXT_API_BASE_URL 是 http：管理者的權杖以明文傳給 API，請改用 https 或由平台加密這段連線')
  }
  if (!secure) warnings.push('NUXT_COOKIE_SECURE=false：工作階段 cookie 可能經明文送出，只能用在本機測試')
  if (secure && isRemoteHttp(String(config.appOrigin ?? ''))) {
    problems.push('NUXT_APP_ORIGIN 是 http，但 cookie 設為 secure；請改用 https')
  }
  return { problems, warnings }
}
