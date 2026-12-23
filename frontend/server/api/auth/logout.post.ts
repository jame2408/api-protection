import { prepareLogout } from '../../utils/oidc'
import { oidcEnabled } from '../../utils/oidc-config'
import { endSession } from '../../utils/session'

export default defineEventHandler(async (event) => {
  // OIDC 模式另外回傳下一步：瀏覽器要導覽過去，IdP 的工作階段才會結束。
  if (oidcEnabled(useRuntimeConfig(event))) return { ok: true, next: await prepareLogout(event) }

  await endSession(event)
  return { ok: true }
})
