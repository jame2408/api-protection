import { developmentSecretCheck } from '../utils/development-secrets'
import { oidcProblems } from '../utils/oidc-config'
import { transportCheck } from '../utils/transport-config'

// 缺設定就拒絕啟動，而不是等到第一次登入才壞。
export default defineNitroPlugin(() => {
  if (import.meta.dev) return

  const config = useRuntimeConfig()
  const problems: string[] = []
  if (!/^https?:\/\/.+/.test(config.apiBaseUrl)) problems.push('NUXT_API_BASE_URL 必須是 http(s) URL')
  if (config.sessionPassword.length < 32) problems.push('NUXT_SESSION_PASSWORD 至少 32 字元')
  const secrets = developmentSecretCheck(config)
  const transport = transportCheck(config)
  problems.push(...oidcProblems(config), ...secrets.problems, ...transport.problems)
  for (const warning of [...secrets.warnings, ...transport.warnings]) console.warn(`[config] ${warning}`)

  if (problems.length > 0) {
    console.error(`[config] ${problems.join('；')}`)
    process.exit(1)
  }
})
