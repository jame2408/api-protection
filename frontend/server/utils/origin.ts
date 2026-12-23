const SAFE_METHODS = ['GET', 'HEAD', 'OPTIONS']

/** 狀態變更請求必須帶與本站同主機的 Origin（防 CSRF）。反向代理必須保留 Host。 */
export function isAllowedOrigin(
  method: string,
  origin: string | undefined,
  host: string | undefined,
  fetchSite?: string,
): boolean {
  if (SAFE_METHODS.includes(method)) return true
  if (fetchSite && fetchSite !== 'same-origin') return false
  if (!origin || !host) return false
  try {
    return new URL(origin).host === host.toLowerCase()
  }
  catch {
    return false
  }
}
