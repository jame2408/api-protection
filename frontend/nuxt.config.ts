export default defineNuxtConfig({
  modules: ['@nuxt/ui', '@nuxt/eslint'],

  // 純客戶端渲染：HTML 不帶任何使用者資料，token 沒有機會進到頁面 payload。
  ssr: false,

  devtools: { enabled: false },

  app: {
    head: {
      htmlAttrs: { lang: 'zh-Hant-TW' },
      title: 'API 金鑰管理',
      meta: [{ name: 'viewport', content: 'width=device-width, initial-scale=1' }],
    },
  },

  css: ['~/assets/css/main.css'],

  // 伺服器端設定，由 NUXT_API_BASE_URL、NUXT_SESSION_PASSWORD、NUXT_COOKIE_SECURE 覆寫。
  // 全部只在伺服器端；登入方式由 /api/auth/session 告知介面。
  runtimeConfig: {
    apiBaseUrl: '',
    sessionPassword: '',
    // NUXT_ALLOW_DEVELOPMENT_SECRETS=true：本機 compose 用公開的開發值啟動。
    allowDevelopmentSecrets: '',
    cookieSecure: !import.meta.dev,
    // NUXT_INTERNAL_TRAFFIC_ENCRYPTED=true：到 API 的 http 連線由平台加密（service mesh），不警告。
    internalTrafficEncrypted: '',
    // NUXT_APP_ORIGIN：OIDC 模式必填，redirect_uri 由它組出。
    appOrigin: '',
    // NUXT_OIDC_*：設定 issuer 即停用貼 token 登入。claim 名稱需與 API 的 Jwt:Claims:* 一致。
    oidc: {
      issuer: '',
      clientId: '',
      clientSecret: '',
      scope: 'openid profile',
      roleClaim: 'role',
      tenantIdClaim: 'tenantId',
      consumerIdClaim: 'consumerId',
      // 使用者上次在 IdP 輸入憑證超過這麼久，就要重新驗證。
      maxAgeSeconds: 43_200,
    },
  },

  routeRules: {
    '/**': {
      headers: {
        'X-Frame-Options': 'DENY',
        'X-Content-Type-Options': 'nosniff',
        'Referrer-Policy': 'no-referrer',
        'Permissions-Policy': 'camera=(), microphone=(), geolocation=()',
        'Cross-Origin-Opener-Policy': 'same-origin',
      },
    },
    '/api/**': { headers: { 'Cache-Control': 'no-store' } },
  },

  compatibilityDate: '2026-12-01',

  typescript: { strict: true },

  // 外部字型與圖示 CDN 一律不用（CSP 只允許同源）。
  ui: { fonts: false, colorMode: false },
  icon: {
    // 圖示在建置時打包進前端：伺服器端點未登入即可呼叫，不同查詢會一直占用記憶體。
    provider: 'none',
    fallbackToApi: false,
    serverBundle: false,
    clientBundle: { scan: true },
  },
})
