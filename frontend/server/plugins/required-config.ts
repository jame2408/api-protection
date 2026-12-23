import { oidcProblems } from '../utils/oidc-config'

// 缺設定就拒絕啟動，而不是等到第一次登入才壞。
export default defineNitroPlugin(() => {
  if (import.meta.dev) return

  const config = useRuntimeConfig()
  const problems: string[] = []
  if (!/^https?:\/\/.+/.test(config.apiBaseUrl)) problems.push('NUXT_API_BASE_URL 必須是 http(s) URL')
  if (config.sessionPassword.length < 32) problems.push('NUXT_SESSION_PASSWORD 至少 32 字元')
  problems.push(...oidcProblems(config))

  if (problems.length > 0) {
    console.error(`[config] ${problems.join('；')}`)
    process.exit(1)
  }
})
