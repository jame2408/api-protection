// 加密後的值可能超過單一 cookie 的 4 KiB 上限（IdP 的 token 很大），分段存放。
import { deleteCookie, getCookie, sealSession, setCookie, unsealSession, type H3Event, type SessionConfig } from 'h3'

const CHUNK_SIZE = 3800
const MAX_CHUNKS = 5
// 常見代理的單行標頭上限是 8k；Cookie 超過就每個請求都被擋，使用者只能手動清除。
const MAX_COOKIE_LENGTH = 7000

export interface SealedCookie {
  name: string
  maxAge: number
  sameSite: 'strict' | 'lax'
  path: string
}

const partName = (name: string, index: number) => (index === 0 ? name : `${name}.${index}`)

function sessionConfig(event: H3Event, cookie: SealedCookie): SessionConfig & { name: string } {
  const config = useRuntimeConfig(event)
  const secure = String(config.cookieSecure) !== 'false'
  return {
    // __Host- 讓瀏覽器拒收子網域或純 HTTP 寫入的同名 cookie；它要求 Secure 且 Path=/。
    name: secure ? `__Host-${cookie.name}` : cookie.name,
    password: config.sessionPassword,
    maxAge: cookie.maxAge,
    // 不接受以 header 帶入。
    sessionHeader: false,
    cookie: {
      httpOnly: true,
      sameSite: cookie.sameSite,
      secure,
      path: secure ? '/' : cookie.path,
    },
  }
}

/** 超過 Cookie 長度上限時什麼都不寫，回 false。 */
export async function writeSealed(event: H3Event, cookie: SealedCookie, data: object): Promise<boolean> {
  const write = await prepareSealed(event, cookie, data)
  write?.()
  return Boolean(write)
}

/** 先確認放得下，回傳實際寫入的動作；放不下回 null。 */
export async function prepareSealed(event: H3Event, cookie: SealedCookie, data: object): Promise<(() => void) | null> {
  const config = sessionConfig(event, cookie)
  // 一律建立新的內容：useSession 會沿用舊 cookie 的建立時間與效期。
  event.context.sessions = {
    ...event.context.sessions,
    [config.name]: { id: crypto.randomUUID(), createdAt: Date.now(), data: { ...data } },
  }
  const sealed = await sealSession(event, config)
  const parts = sealed.match(new RegExp(`.{1,${CHUNK_SIZE}}`, 'g'))!
  const length = parts.reduce((total, part, index) => total + `${partName(config.name, index)}=${part}; `.length, 0)
  if (length > MAX_COOKIE_LENGTH) return null

  return () => writeParts(event, cookie, config, parts)
}

function writeParts(event: H3Event, cookie: SealedCookie, config: ReturnType<typeof sessionConfig>, parts: string[]): void {
  for (let index = 0; index < MAX_CHUNKS; index++) {
    const name = partName(config.name, index)
    const part = parts[index]
    if (part) setCookie(event, name, part, { ...config.cookie, maxAge: cookie.maxAge })
    // 上一份比較長時留下的分段。
    else if (getCookie(event, name) !== undefined) deleteCookie(event, name, config.cookie || undefined)
  }
}

export function hasCookie(event: H3Event, cookie: SealedCookie): boolean {
  return Boolean(getCookie(event, sessionConfig(event, cookie).name))
}

/** 沒有、過期、缺段或被竄改一律回 null。 */
export async function readSealed(event: H3Event, cookie: SealedCookie): Promise<Record<string, unknown> | null> {
  const config = sessionConfig(event, cookie)
  let sealed = ''
  for (let index = 0; index < MAX_CHUNKS; index++) {
    const part = getCookie(event, partName(config.name, index))
    if (!part) break
    sealed += part
  }
  if (!sealed) return null

  try {
    const { data } = await unsealSession(event, config, sealed)
    return data ?? null
  }
  catch {
    return null
  }
}

export function clearSealed(event: H3Event, cookie: SealedCookie): void {
  const config = sessionConfig(event, cookie)
  const options = config.cookie || undefined
  for (let index = 0; index < MAX_CHUNKS; index++) {
    const name = partName(config.name, index)
    if (index === 0 || getCookie(event, name) !== undefined) deleteCookie(event, name, options)
  }
}
