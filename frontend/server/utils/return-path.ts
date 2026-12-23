const BASE = 'http://local.invalid'
const MAX_LENGTH = 512

/** 登入後的返回路徑只接受站內頁面，其他一律回首頁（open redirect）。 */
export function safeReturnPath(value: unknown): string {
  if (typeof value !== 'string' || value.length > MAX_LENGTH || !value.startsWith('/')) return '/'
  // 瀏覽器把反斜線當斜線、並忽略控制字元。
  if ([...value].some(c => c === '\\' || c <= ' ')) return '/'

  const url = new URL(value, BASE)
  // 正規化後仍可能以 // 開頭（例如 /..//host）。
  if (url.origin !== BASE || url.pathname.startsWith('//') || url.pathname.startsWith('/api/') || url.pathname === '/login') {
    return '/'
  }
  return `${url.pathname}${url.search}${url.hash}`
}
