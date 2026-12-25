import { prepareLogout } from '../../utils/oidc'
import { oidcEnabled } from '../../utils/oidc-config'
import { revokeToken } from '../../utils/revoke'
import { endSession, storedSession } from '../../utils/session'

export default defineEventHandler(async (event) => {
  const session = await storedSession(event)
  // 不論作廢結果如何都完成登出；沒確認到時讓介面提示使用者。
  const result = !session || await revokeToken(event, session.token)
    ? { ok: true }
    : { ok: true, revoked: false }

  // OIDC 模式另外回傳下一步：瀏覽器要導覽過去，IdP 的工作階段才會結束。
  if (oidcEnabled(useRuntimeConfig(event))) return { ...result, next: await prepareLogout(event, session?.idToken) }

  await endSession(event)
  return result
})
