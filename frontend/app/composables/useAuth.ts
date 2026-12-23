import { can, type Permission, type SessionUser } from '~~/shared/utils/roles'

export function useAuth() {
  const user = useState<SessionUser | null>('auth-user', () => null)
  const loaded = useState('auth-loaded', () => false)

  async function load() {
    if (loaded.value) return
    const session = await $fetch<{ user: SessionUser | null }>('/api/auth/session')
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
    await $fetch('/api/auth/logout', { method: 'POST' })
    forget()
    await navigateTo('/login')
  }

  const allows = (permission: Permission) => can(user.value?.role, permission)

  return { user, load, login, logout, forget, allows }
}
