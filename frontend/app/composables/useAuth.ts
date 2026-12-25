import { can, type Permission, type SessionUser } from '~~/shared/utils/roles'

// OIDC 登出會整頁導到 IdP 再回來，提示要跨頁保留；只存旗標。
const UNCONFIRMED_KEY = 'apikm.logoutUnconfirmed'

/** 上一次登出伺服器沒有確認作廢時回 true，只回一次。 */
export function takeUnconfirmedLogout(): boolean {
  const unconfirmed = sessionStorage.getItem(UNCONFIRMED_KEY) !== null
  sessionStorage.removeItem(UNCONFIRMED_KEY)
  return unconfirmed
}

export function useAuth() {
  const user = useState<SessionUser | null>('auth-user', () => null)
  const loaded = useState('auth-loaded', () => false)

  const loginMode = useState<'token' | 'oidc'>('auth-login-mode', () => 'token')

  async function load() {
    if (loaded.value) return
    const session = await $fetch<{ user: SessionUser | null, loginMode: 'token' | 'oidc' }>('/api/auth/session')
    loginMode.value = session.loginMode
    user.value = session.user
    loaded.value = true
  }

  async function login(token: string) {
    const session = await $fetch<{ user: SessionUser }>('/api/auth/login', { method: 'POST', body: { token } })
    user.value = session.user
    loaded.value = true
  }

  function forget() {
    user.value = null
    useState('tenant-id').value = null
  }

  async function logout() {
    const { next, revoked } = await $fetch<{ next?: string, revoked?: false }>('/api/auth/logout', { method: 'POST' })
    if (revoked === false) sessionStorage.setItem(UNCONFIRMED_KEY, '1')
    forget()
    // IdP 的 end-session 需要整頁導覽。
    if (next) window.location.assign(next)
    else await navigateTo('/login')
  }

  const allows = (permission: Permission) => can(user.value?.role, permission)

  return { user, loginMode, load, login, logout, forget, allows }
}
