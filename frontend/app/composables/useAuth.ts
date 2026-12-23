import { can, type Permission, type SessionUser } from '~~/shared/utils/roles'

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
    const { next } = await $fetch<{ next?: string }>('/api/auth/logout', { method: 'POST' })
    forget()
    // IdP 的 end-session 需要整頁導覽。
    if (next) window.location.assign(next)
    else await navigateTo('/login')
  }

  const allows = (permission: Permission) => can(user.value?.role, permission)

  return { user, loginMode, load, login, logout, forget, allows }
}
