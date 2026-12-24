import { expect, test } from '@playwright/test'
import { login } from './login'

test('沒有圖示端點；圖示打包在前端照常顯示，不連外部服務', async ({ page }) => {
  // 未登入就能打的端點：每種查詢組合都會留在伺服器記憶體。
  const probe = await page.request.get('/api/_nuxt_icon/lucide.json?icons=plus,search')
  expect(await probe.text()).not.toContain('"icons"')

  const external: string[] = []
  page.on('request', (request) => {
    if (!request.url().startsWith('http://localhost:') || request.url().includes('_nuxt_icon')) external.push(request.url())
  })
  await login(page, { role: 'PlatformAdmin' })
  await page.getByRole('navigation', { name: '主選單' }).getByRole('link', { name: '租戶' }).click()

  for (const name of ['log-out', 'copy', 'plus']) {
    const icon = page.locator(`.iconify.i-lucide-${name}`).first()
    await expect(icon).toBeVisible()
    await expect.poll(() => icon.evaluate((element) => {
      const style = getComputedStyle(element)
      return `${style.maskImage}${style.backgroundImage}`
    })).toContain('data:image/svg+xml')
  }
  expect(external).toEqual([])
})
