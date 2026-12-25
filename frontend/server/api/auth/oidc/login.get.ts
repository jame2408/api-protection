import { getRequestHeader, sendRedirect } from 'h3'
import { beginLogin, requireOidc } from '../../../utils/oidc'

export default defineEventHandler(async (event) => {
  requireOidc(event)
  // 別的網站不能替使用者發起登入；停在登入頁，由使用者自己按。舊瀏覽器沒有這個標頭。
  if (getRequestHeader(event, 'sec-fetch-site') === 'cross-site') return sendRedirect(event, '/login')
  return sendRedirect(event, await beginLogin(event))
})
