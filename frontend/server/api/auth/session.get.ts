import { oidcEnabled } from '../../utils/oidc-config'
import { readSession } from '../../utils/session'

// 只回介面需要的宣告與登入方式，絕不回 token。
export default defineEventHandler(async (event) => {
  const session = await readSession(event)
  return { user: session?.user ?? null, loginMode: oidcEnabled(useRuntimeConfig(event)) ? 'oidc' : 'token' }
})
