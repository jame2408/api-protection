// 獨立設定：需要已啟動的 compose oidc profile，不隨預設 e2e 跑。
import { defineConfig, devices } from '@playwright/test'

export default defineConfig({
  testDir: './e2e',
  testMatch: 'oidc.spec.ts',
  // 失敗快照可能含帳密欄位或資料，不留輸出檔；trace 會錄下 token，關閉。
  preserveOutput: 'never',
  workers: 1,
  reporter: 'list',
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:3000',
    trace: 'off',
    screenshot: 'off',
    video: 'off',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
})
