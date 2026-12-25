import { defineConfig, devices } from '@playwright/test'

// 換埠可以同時跑多組。
const APP_PORT = Number(process.env.E2E_APP_PORT ?? 4011)
const API_PORT = Number(process.env.E2E_API_PORT ?? 4010)

// E2E_BASE_URL 指向已啟動的前端（背後是真後端）時，只跑 live.spec.ts，不啟動任何伺服器。
// 預設模式跑的是建置產物配假 API，先 npm run build。
const liveUrl = process.env.E2E_BASE_URL
const live = Boolean(liveUrl) || process.env.npm_lifecycle_event === 'test:e2e:live'
if (live && (!liveUrl || !process.env.E2E_ADMIN_TOKEN)) {
  throw new Error('live 模式需要 E2E_BASE_URL 與 E2E_ADMIN_TOKEN')
}
// 流程會留下刪不掉的資料（稽核、scope 登錄），不能不小心指到別人的環境。
if (live && process.env.E2E_ALLOW_REMOTE !== 'true'
  && !/^(localhost|.+\.localhost|127\.0\.0\.1|\[::1\])$/.test(new URL(liveUrl!).hostname)) {
  throw new Error('E2E_BASE_URL 不是本機；確定要對這個環境建立測試資料時，設 E2E_ALLOW_REMOTE=true')
}
export default defineConfig({
  testDir: './e2e',
  testMatch: live ? 'live.spec.ts' : ['admin.spec.ts', 'platform.spec.ts', 'leak.spec.ts', 'security.spec.ts', 'signature.spec.ts', 'team.spec.ts'],
  // 失敗時的頁面快照可能含金鑰，live 模式不留任何輸出檔。
  preserveOutput: live ? 'never' : 'always',
  fullyParallel: false,
  workers: 1,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: {
    baseURL: liveUrl ?? `http://localhost:${APP_PORT}`,
    // trace 會錄下輸入值與回應本文，live 模式一律關閉。
    trace: live ? 'off' : 'retain-on-failure',
    screenshot: 'off',
    video: 'off',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: live
    ? undefined
    : [
        {
          command: 'node e2e/mock-api.mjs',
          url: `http://127.0.0.1:${API_PORT}/api/v1/ready`,
          env: { MOCK_API_PORT: String(API_PORT) },
          reuseExistingServer: false,
        },
        {
          command: 'node .output/server/index.mjs',
          url: `http://localhost:${APP_PORT}/api/health`,
          env: {
            PORT: String(APP_PORT),
            NUXT_API_BASE_URL: `http://127.0.0.1:${API_PORT}`,
            NUXT_SESSION_PASSWORD: 'fake-session-password-for-e2e-only-000000',
          },
          reuseExistingServer: false,
        },
      ],
})
