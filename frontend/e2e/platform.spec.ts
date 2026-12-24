import { expect, test, type Page } from '@playwright/test'
import { login } from './login'

const menu = (page: Page) => page.getByRole('navigation', { name: '主選單' })

/** 用同一個工作階段在介面之外改設定，模擬別的管理員。 */
async function putSettings(page: Page, change: Record<string, unknown>) {
  const current = await (await page.request.get('/api/bff/admin/settings')).json()
  const { maxGracePeriodDays, suspendedTenantBlocksKeys, securityEventRetentionDays, version } = current
  const response = await page.request.put('/api/bff/admin/settings', {
    headers: { origin: new URL(page.url()).origin },
    data: { maxGracePeriodDays, suspendedTenantBlocksKeys, securityEventRetentionDays, version, ...change },
  })
  expect(response.status()).toBe(200)
}

test('PlatformAdmin 修改平台設定：儲存前確認並講明後果，版本過期時提示重新載入', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()

  const grace = page.getByRole('spinbutton', { name: '輪替寬限期上限（天）' })
  const blocks = page.getByRole('checkbox', { name: '暫停租戶即停用金鑰' })
  const save = page.getByRole('button', { name: '儲存', exact: true })
  await expect(grace).toHaveValue('7')
  await expect(blocks).toBeChecked()

  await save.click()
  await expect(page.getByRole('alert')).toContainText('沒有任何變更')
  await grace.fill('366')
  await save.click()
  await expect(page.getByRole('alert')).toContainText('寬限期上限須為 1 到 365')

  await grace.fill('14')
  await blocks.click()
  await save.click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('輪替寬限期上限（天）：7 → 14')
  await expect(dialog).toContainText('已暫停租戶的金鑰仍會通過驗證')
  await dialog.getByRole('button', { name: '確認儲存' }).click()
  await expect(dialog).toBeHidden()
  await expect(page.getByText('平台設定已更新。')).toBeVisible()
  await expect(grace).toHaveValue('14')
  await expect(blocks).not.toBeChecked()

  await putSettings(page, { securityEventRetentionDays: 30 })
  await grace.fill('21')
  await save.click()
  await dialog.getByRole('button', { name: '確認儲存' }).click()
  await expect(dialog.getByRole('alert')).toContainText('資料已被其他人變更')
  await dialog.getByRole('button', { name: '重新整理' }).click()
  await expect(dialog).toBeHidden()
  await expect(grace).toHaveValue('14')
  await expect(page.getByRole('spinbutton', { name: '安全事件保留天數' })).toHaveValue('30')

  await putSettings(page, { maxGracePeriodDays: 7, suspendedTenantBlocksKeys: true, securityEventRetentionDays: 90 })
})

test('SecurityAdmin 只能看平台設定；租戶角色沒有入口', async ({ page }) => {
  await login(page, { role: 'SecurityAdmin' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()
  await expect(page.getByRole('spinbutton', { name: '輪替寬限期上限（天）' })).toBeDisabled()
  await expect(page.getByRole('checkbox', { name: '暫停租戶即停用金鑰' })).toBeDisabled()
  await expect(page.getByRole('button', { name: '儲存', exact: true })).toHaveCount(0)

  await page.getByRole('button', { name: '登出' }).click()
  await login(page)
  await expect(menu(page).getByRole('link', { name: '平台設定' })).toHaveCount(0)
  await page.goto('/settings')
  await expect(page).toHaveURL(/\/$/)
})

test('安全事件：依條件篩選，顯示次數與時間，不顯示總數', async ({ page }) => {
  await login(page, { role: 'SecurityAdmin' })
  await menu(page).getByRole('link', { name: '安全事件' }).click()

  const rows = page.getByTestId('security-event')
  await expect(rows).toHaveCount(2)
  await expect(rows.first()).toContainText('登入權杖遭拒')
  await expect(rows.first()).toContainText('已過期')
  await expect(rows.first()).toContainText('12 次')
  await expect(rows.first()).toContainText('首次')
  await expect(rows.first()).toContainText('最近')
  await expect(page.getByText('第 1 頁')).toBeVisible()
  await expect(page.getByText(/共 .* 筆/)).toHaveCount(0)

  await page.getByRole('button', { name: '下一頁' }).click()
  await expect(rows).toHaveCount(2)
  await expect(rows.first()).toContainText('跨租戶存取遭拒')
  await expect(rows.first()).toContainText('存取其他租戶')
  await expect(rows.first()).toContainText('示範租戶 Acme')
  await expect(rows.last()).toContainText('角色不足')
  await expect(rows.last()).toContainText('該分鐘的來源組合過多')
  await expect(rows.last()).toContainText('340 次')

  // 租戶篩選也找得到以它為目標的事件。
  await page.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name: '示範租戶 Acme' }).click()
  await page.getByRole('button', { name: '查詢' }).click()
  await expect(rows).toHaveCount(2)
  await expect(rows.last()).toContainText('目標租戶 示範租戶 Acme')
  await page.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name: '全部' }).click()

  await page.getByRole('combobox', { name: '類型' }).click()
  await page.getByRole('option', { name: 'API 金鑰驗證失敗' }).click()
  await page.getByRole('button', { name: '查詢' }).click()
  await expect(rows).toHaveCount(1)
  await expect(rows.first()).toContainText('198.51.100.7')

  await page.getByRole('textbox', { name: '來源 IP' }).fill('203.0.113.250')
  await page.getByRole('button', { name: '查詢' }).click()
  await expect(page.getByText('沒有符合條件的安全事件。')).toBeVisible()
})

test('租戶管理員沒有安全事件入口', async ({ page }) => {
  await login(page)
  await expect(menu(page).getByRole('link', { name: '安全事件' })).toHaveCount(0)
  await page.goto('/security-events')
  await expect(page).toHaveURL(/\/$/)
})

test('輪替：寬限期上限依平台設定；取不到設定的角色由後端錯誤碼提示', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await menu(page).getByRole('link', { name: '租戶' }).click()
  await menu(page).getByRole('link', { name: '金鑰', exact: true }).click()
  await page.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name: '示範租戶 Acme' }).click()
  const row = page.getByTestId('key-row').filter({ hasText: 'grace-limit' })
  await row.getByRole('button', { name: '輪替' }).click()

  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('沿用原金鑰的 IP 白名單與限流')
  await expect(dialog).toContainText('最長 7 天（168 小時）')
  await dialog.getByRole('spinbutton', { name: '寬限期（小時）' }).fill('169')
  await dialog.getByRole('button', { name: '確認輪替' }).click()
  await expect(dialog.getByRole('alert')).toContainText('1 到 168')
  await page.keyboard.press('Escape')

  await page.getByRole('button', { name: '登出' }).click()
  await login(page)
  await menu(page).getByRole('link', { name: '金鑰', exact: true }).click()
  await row.getByRole('button', { name: '輪替' }).click()
  await dialog.getByRole('spinbutton', { name: '寬限期（小時）' }).fill('169')
  await dialog.getByRole('button', { name: '確認輪替' }).click()
  await expect(dialog.getByRole('alert')).toContainText('超過平台設定的上限')
})

test('輪替中的金鑰可以暫停，恢復後回到輪替中', async ({ page }) => {
  await login(page)
  await menu(page).getByRole('link', { name: '金鑰', exact: true }).click()
  const row = page.getByTestId('key-row').filter({ hasText: 'pause-me' }).filter({ hasText: /輪替中|已暫停/ })
  await row.getByRole('button', { name: '暫停' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('寬限期截止時間不變')
  await dialog.getByRole('textbox', { name: '原因' }).fill('調查中')
  await dialog.getByRole('button', { name: '確認暫停' }).click()
  await expect(row).toContainText('已暫停')
  await row.getByRole('button', { name: '恢復' }).click()
  await dialog.getByRole('button', { name: '確認恢復' }).click()
  await expect(row).toContainText('輪替中')
})

test('資安層級的暫停：租戶管理員不能恢復，資安管理員可以把租戶的暫停升級', async ({ page }) => {
  const row = page.getByTestId('key-row').filter({ hasText: 'pause-me' }).filter({ hasText: /輪替中|已暫停/ })
  const dialog = page.getByRole('dialog')
  const openKeys = async (role: string) => {
    await login(page, { role })
    await menu(page).getByRole('link', { name: '金鑰', exact: true }).click()
    if (role !== 'TenantAdmin') {
      await page.getByRole('combobox', { name: '租戶' }).click()
      await page.getByRole('option', { name: '示範租戶 Acme' }).click()
    }
  }
  const suspend = async () => {
    await row.getByRole('button', { name: '暫停' }).click()
    await dialog.getByRole('textbox', { name: '原因' }).fill('調查中')
    await dialog.getByRole('button', { name: '確認暫停' }).click()
    await expect(dialog).toBeHidden()
  }
  const logout = () => page.getByRole('button', { name: '登出' }).click()

  await openKeys('TenantAdmin')
  await suspend()
  await expect(row).toContainText('已暫停')
  // 畫面過期時按到恢復，仍要看得懂為什麼被拒。
  await page.route('**/resume', route => route.fulfill({ status: 403, json: { errorCode: 'RESUME_REQUIRES_SECURITY_ADMIN' } }))
  await row.getByRole('button', { name: '恢復' }).click()
  await dialog.getByRole('button', { name: '確認恢復' }).click()
  await expect(dialog.getByRole('alert')).toContainText('需由資安管理員恢復')
  await page.keyboard.press('Escape')
  await page.unroute('**/resume')
  await logout()

  await openKeys('SecurityAdmin')
  await row.getByRole('button', { name: '暫停' }).click()
  await expect(dialog).toContainText('改由資安層級暫停後，租戶管理員不能自行恢復')
  await page.keyboard.press('Escape')
  await suspend()
  await expect(row.getByRole('button', { name: '暫停' })).toHaveCount(0)
  await logout()

  await openKeys('TenantAdmin')
  await expect(row.getByRole('button', { name: '撤銷' })).toBeVisible()
  await expect(row.getByRole('button', { name: '恢復' })).toHaveCount(0)
  await row.getByRole('link', { name: '詳情' }).click()
  await expect(page.getByText('由資安管理員暫停，需由資安管理員恢復')).toBeVisible()
  await expect(page.getByRole('button', { name: '恢復' })).toHaveCount(0)
  await logout()

  await openKeys('SecurityAdmin')
  await row.getByRole('button', { name: '恢復' }).click()
  await dialog.getByRole('button', { name: '確認恢復' }).click()
  await expect(row).toContainText('輪替中')
})
