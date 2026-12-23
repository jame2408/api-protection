import { readSession } from '../../utils/session'

// 只回介面需要的宣告，絕不回 token。
export default defineEventHandler(async (event) => {
  const session = await readSession(event)
  return { user: session?.user ?? null }
})
