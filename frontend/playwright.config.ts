import { defineConfig, devices } from '@playwright/test'

const APP_PORT = 4011
const API_PORT = 4010

// 跑的是建置產物，先 npm run build。
export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  workers: 1,
  forbidOnly: !!process.env.CI,
  reporter: 'list',
  use: { baseURL: `http://localhost:${APP_PORT}`, trace: 'retain-on-failure' },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: [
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
