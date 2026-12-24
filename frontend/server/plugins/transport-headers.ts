import { removeResponseHeader, setResponseHeader } from 'h3'

// HSTS 跟著 cookieSecure：關掉它代表本站走純 HTTP。
export default defineNitroPlugin((nitro) => {
  nitro.hooks.hook('request', (event) => {
    if (String(useRuntimeConfig(event).cookieSecure) !== 'false') {
      setResponseHeader(event, 'Strict-Transport-Security', 'max-age=31536000')
    }
  })
  // Nuxt 的 renderer 固定加上 X-Powered-By，沒有設定可關。
  nitro.hooks.hook('beforeResponse', event => removeResponseHeader(event, 'x-powered-by'))
})
