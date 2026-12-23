import type { Permission } from '~~/shared/utils/roles'

declare module '#app' {
  interface PageMeta {
    permission?: Permission
  }
}

export default defineNuxtRouteMiddleware(async (to) => {
  const { user, loginMode, load, allows } = useAuth()
  await load()

  if (to.path === '/login') return user.value ? navigateTo('/') : undefined
  if (!user.value) {
    // 貼 token 登入不帶返回路徑，維持原行為。
    const returnTo = loginMode.value === 'oidc' && to.fullPath !== '/' ? { returnTo: to.fullPath } : undefined
    return navigateTo({ path: '/login', query: returnTo })
  }
  // 只是不顯示用不到的頁面；授權由 API 判定。
  if (to.meta.permission && !allows(to.meta.permission)) return navigateTo('/')
})
