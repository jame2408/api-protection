import { expect, test, type Page } from '@playwright/test'
import { fakeToken } from '../test/fake-token'
import { login, tenantId } from './login'

const menu = (page: Page) => page.getByRole('navigation', { name: '主選單' })

/** 用同一個工作階段在介面之外改設定，模擬別的管理員。 */
async function putSettings(page: Page, change: Record<string, unknown>) {
  const current = await (await page.request.get('/api/bff/admin/settings')).json()
  const { updatedAt: _at, updatedBy: _by, ...editable } = current
  const response = await page.request.put('/api/bff/admin/settings', {
    headers: { origin: new URL(page.url()).origin },
    data: { ...editable, ...change },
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

test('縮短稽核保留天數要看過刪除筆數再確認一次', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()

  const audit = page.getByRole('spinbutton', { name: '稽核紀錄保留天數' })
  await expect(audit).toHaveValue('1095')
  const save = page.getByRole('button', { name: '儲存', exact: true })
  await audit.fill('364')
  await save.click()
  await expect(page.getByRole('alert')).toContainText('稽核紀錄保留天數須為 365 到 3650')

  await audit.fill('365')
  await save.click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('稽核紀錄保留天數：1095 → 365')
  await expect(dialog).toContainText('會永久刪除')
  await dialog.getByRole('button', { name: '確認儲存' }).click()
  await expect(dialog).toContainText('約 1,234 筆稽核紀錄')
  await dialog.getByRole('button', { name: '永久刪除並儲存' }).click()
  await expect(dialog).toBeHidden()
  await expect(audit).toHaveValue('365')

  await putSettings(page, { auditRetentionDays: 1095 })
})

test('管理 API 限速：範圍檢查、確認視窗列出變更、儲存後帶回', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()

  const general = page.getByRole('spinbutton', { name: '每位登入者的請求上限（每分鐘）' })
  const heavy = page.getByRole('spinbutton', { name: '每位登入者的較重操作上限（每分鐘）' })
  const anonymous = page.getByRole('spinbutton', { name: '每個未登入來源的請求上限（每分鐘）' })
  await expect(general).toHaveValue('300')
  await expect(heavy).toHaveValue('30')
  await expect(anonymous).toHaveValue('60')
  await expect(page.getByText('不是 API 金鑰的限流')).toBeVisible()

  const save = page.getByRole('button', { name: '儲存', exact: true })
  await heavy.fill('4')
  await save.click()
  await expect(page.getByRole('alert')).toContainText('較重操作上限須為 5 到 1000')

  await general.fill('600')
  await heavy.fill('10')
  await anonymous.fill('20')
  await save.click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('每位登入者的請求上限（每分鐘）：300 → 600')
  await expect(dialog).toContainText('每位登入者的較重操作上限（每分鐘）：30 → 10')
  await expect(dialog).toContainText('每個未登入來源的請求上限（每分鐘）：60 → 20')
  await dialog.getByRole('button', { name: '確認儲存' }).click()
  await expect(dialog).toBeHidden()
  await expect(general).toHaveValue('600')

  await putSettings(page, {
    managementRequestsPerMinute: 300, heavyOperationsPerMinute: 30, anonymousRequestsPerMinute: 60,
  })
})

test('查詢被限速：顯示要等幾秒，仍維持登入', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin', sub: 'fake-throttled' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()

  const alert = page.getByRole('alert').filter({ hasText: 'RATE_LIMITED' }).first()
  await expect(alert).toContainText('請求太頻繁，請在 12 秒後再試。')
  await expect(page.getByTestId('session-role')).toBeVisible()
})

test('登入被限速：顯示要等幾秒，不說成權杖錯誤', async ({ page }) => {
  await page.goto('/login')
  await page.getByRole('textbox', { name: 'JWT' }).fill(fakeToken({ sub: 'fake-throttled-login' }))
  await page.getByRole('button', { name: '登入' }).click()

  await expect(page.getByRole('alert')).toContainText('請求太頻繁，請在 12 秒後再試。')
  await expect(page).toHaveURL(/\/login$/)
})

test('安全事件的限速類型與原因有中文', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await page.route('**/api/bff/admin/security-events**', route => route.fulfill({
    json: {
      data: ['user', 'heavy', 'anonymous'].map(reason => ({
        eventId: reason, type: 'RATE_LIMITED', reason, count: 1,
        firstSeenAt: '2026-01-01T00:00:00Z', lastSeenAt: '2026-01-01T00:00:00Z',
      })),
      pagination: { nextCursor: null, hasMore: false },
    },
  }))
  await menu(page).getByRole('link', { name: '安全事件' }).click()

  const events = page.getByTestId('security-event')
  await expect(events).toHaveCount(3)
  await expect(events.nth(0)).toContainText('請求遭限速')
  await expect(events.nth(1)).toContainText('較重操作上限')
  await expect(events.nth(2)).toContainText('未登入來源')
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

test('資安層級的暫停：租戶管理員不能恢復，安全管理員可以把租戶的暫停升級', async ({ page }) => {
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
  await expect(dialog.getByRole('alert')).toContainText('需由安全管理員恢復')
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
  await expect(page.getByText('由安全管理員暫停，需由安全管理員恢復')).toBeVisible()
  await expect(page.getByRole('button', { name: '恢復' })).toHaveCount(0)
  await logout()

  await openKeys('SecurityAdmin')
  await row.getByRole('button', { name: '恢復' }).click()
  await dialog.getByRole('button', { name: '確認恢復' }).click()
  await expect(row).toContainText('輪替中')
})

test('安全事件：網址帶的篩選條件直接套用', async ({ page }) => {
  await login(page, { role: 'SecurityAdmin' })
  const rows = page.getByTestId('security-event')

  await page.goto('/security-events?type=API_KEY_REJECTED&sourceIp=198.51.100.7')
  await expect(rows).toHaveCount(1)
  await expect(rows.first()).toContainText('198.51.100.7')
  await expect(page.getByRole('textbox', { name: '來源 IP' })).toHaveValue('198.51.100.7')
  await expect(page.getByRole('combobox', { name: '類型' })).toContainText('API 金鑰驗證失敗')

  await page.goto('/security-events?subject=fake-user')
  await expect(rows).toHaveCount(1)
  await expect(page.getByRole('textbox', { name: '使用者' })).toHaveValue('fake-user')

  // 不認得的類型當作沒帶。
  await page.goto('/security-events?type=NOPE')
  await expect(rows).toHaveCount(2)
  await expect(page.getByRole('combobox', { name: '類型' })).toContainText('全部')
})

test('安全告警：預設只看未結案，可確認、結案，並連到安全事件與金鑰', async ({ page }) => {
  await login(page, { role: 'SecurityAdmin' })
  await menu(page).getByRole('link', { name: '安全告警' }).click()

  const open = page.getByRole('region', { name: '未處理' })
  const acknowledged = page.getByRole('region', { name: '已確認' })
  const rows = page.getByTestId('security-alert')
  await expect(open.getByTestId('security-alert')).toHaveCount(3)
  await expect(open).toContainText('共 4 筆')
  await expect(acknowledged.getByTestId('security-alert')).toHaveCount(1)
  await expect(rows.filter({ hasText: '已結案' })).toHaveCount(0)

  const guessing = open.getByTestId('security-alert').filter({ hasText: '198.51.100.7' })
  for (const text of ['猜測金鑰', '高', '未處理', '來源 IP', '累計 120 次', '首次', '最近', '最近通知']) {
    await expect(guessing).toContainText(text)
  }
  await expect(open).toContainText('來源分散或不明')

  await guessing.getByRole('button', { name: '確認' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('之後不再通知，仍會累計次數')
  await dialog.getByRole('button', { name: '標記為已確認' }).click()
  await expect(dialog).toBeHidden()
  await expect(acknowledged.getByTestId('security-alert')).toHaveCount(2)
  const moved = acknowledged.getByTestId('security-alert').filter({ hasText: '198.51.100.7' })
  await expect(moved).toContainText('確認：')
  await expect(moved.getByRole('button', { name: '確認' })).toHaveCount(0)

  await moved.getByRole('button', { name: '結案' }).click()
  await expect(dialog).toContainText('之後再發生會開新的告警')
  await dialog.getByRole('button', { name: '結案' }).click()
  await expect(dialog.getByRole('alert')).toContainText('請填寫結案說明')
  await dialog.getByRole('textbox', { name: '結案說明' }).fill('已封鎖來源')
  await dialog.getByRole('button', { name: '結案' }).click()
  await expect(dialog).toBeHidden()
  await expect(rows.filter({ hasText: '198.51.100.7' })).toHaveCount(0)

  await page.getByRole('combobox', { name: '狀態' }).click()
  await page.getByRole('option', { name: '已結案' }).click()
  await page.getByRole('button', { name: '查詢' }).click()
  const closed = rows.filter({ hasText: '198.51.100.7' })
  await expect(closed).toContainText('結案說明：已封鎖來源')
  await expect(closed.getByRole('button', { name: '結案' })).toHaveCount(0)

  await page.getByRole('combobox', { name: '狀態' }).click()
  await page.getByRole('option', { name: '全部' }).click()
  await page.getByRole('combobox', { name: '類型' }).click()
  await page.getByRole('option', { name: '使用已撤銷的金鑰' }).click()
  await page.getByRole('button', { name: '查詢' }).click()
  await expect(rows).toHaveCount(1)
  await rows.getByRole('button', { name: '查看金鑰' }).click()
  await expect(page).toHaveURL(/\/keys\/44444444-4444-4444-8444-444444444441$/)
  await expect(page.getByRole('heading', { name: /order-service-production-key/ })).toBeVisible()

  await menu(page).getByRole('link', { name: '安全告警' }).click()
  await rows.filter({ hasText: '嘗試跨租戶存取' }).getByRole('link', { name: '查看安全事件' }).click()
  await expect(page).toHaveURL(/\/security-events\?type=CROSS_TENANT_DENIED&subject=fake-user/)
  await expect(page.getByTestId('security-event')).toHaveCount(1)

  await menu(page).getByRole('link', { name: '安全告警' }).click()
  const stale = rows.filter({ hasText: '203.0.113.5' })
  await stale.getByRole('button', { name: '確認' }).waitFor({ state: 'detached' })
  // 別人先結案了：顯示狀態錯誤，重新整理後那一筆離開清單。
  await stale.getByRole('button', { name: '結案' }).click()
  const id = 'cccccccc-0000-4000-8000-000000000005'
  expect((await page.request.post(`/api/bff/admin/security-alerts/${id}/resolve`, {
    headers: { origin: new URL(page.url()).origin }, data: { resolution: '別人處理了' },
  })).status()).toBe(200)
  await dialog.getByRole('textbox', { name: '結案說明' }).fill('重複')
  await dialog.getByRole('button', { name: '結案' }).click()
  await expect(dialog.getByRole('alert')).toContainText('目前的狀態不允許這個操作')
  await dialog.getByRole('button', { name: '重新整理' }).click()
  await expect(stale).toHaveCount(0)
})

test('租戶管理員沒有安全告警入口', async ({ page }) => {
  await login(page)
  await expect(menu(page).getByRole('link', { name: '安全告警' })).toHaveCount(0)
  await page.goto('/security-alerts')
  await expect(page).toHaveURL(/\/$/)
})

test('安全事件告警設定：確認變更與停用後果，版本過期時提示重新載入', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()

  const section = page.getByRole('region', { name: '安全事件告警' })
  const cooldown = section.getByRole('spinbutton', { name: '冷卻時間（分鐘）' })
  const guessing = section.getByRole('group', { name: '猜測金鑰' })
  const threshold = guessing.getByRole('spinbutton', { name: '門檻（次）' })
  const save = section.getByRole('button', { name: '儲存告警設定' })
  await expect(section.getByRole('group')).toHaveCount(5)
  await expect(cooldown).toHaveValue('60')
  await expect(threshold).toHaveValue('50')
  await expect(guessing.getByRole('spinbutton', { name: '時間範圍（分鐘）' })).toHaveValue('5')
  await expect(guessing).toContainText('同一來源 IP')

  await save.click()
  await expect(section.getByRole('alert')).toContainText('沒有任何變更')
  await threshold.fill('0')
  await save.click()
  await expect(section.getByRole('alert')).toContainText('門檻須為 1 到 100000')

  await threshold.fill('30')
  await cooldown.fill('120')
  await guessing.getByRole('checkbox', { name: '啟用' }).click()
  await save.click()
  const dialog = page.getByRole('dialog')
  for (const text of ['冷卻時間（分鐘）：60 → 120', '猜測金鑰門檻（次）：50 → 30', '猜測金鑰啟用：開啟 → 關閉', '停用後，這類攻擊不會通知任何人']) {
    await expect(dialog).toContainText(text)
  }
  await dialog.getByRole('button', { name: '確認儲存' }).click()
  await expect(dialog).toBeHidden()
  await expect(page.getByText('安全事件告警設定已更新。')).toBeVisible()
  await expect(threshold).toHaveValue('30')
  await expect(guessing.getByRole('checkbox', { name: '啟用' })).not.toBeChecked()

  // 別的管理員先改了。
  const current = await (await page.request.get('/api/bff/admin/security-alert-settings')).json()
  expect((await page.request.put('/api/bff/admin/security-alert-settings', {
    headers: { origin: new URL(page.url()).origin },
    data: { cooldownMinutes: 15, rules: current.rules, version: current.version },
  })).status()).toBe(200)
  await threshold.fill('40')
  await save.click()
  await dialog.getByRole('button', { name: '確認儲存' }).click()
  await expect(dialog.getByRole('alert')).toContainText('資料已被其他人變更')
  await dialog.getByRole('button', { name: '重新整理' }).click()
  await expect(dialog).toBeHidden()
  await expect(cooldown).toHaveValue('15')
  await expect(threshold).toHaveValue('30')
})

test('安全事件告警設定：SecurityAdmin 唯讀；兩塊設定各自載入', async ({ page }) => {
  await login(page, { role: 'SecurityAdmin' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()
  const section = page.getByRole('region', { name: '安全事件告警' })
  await expect(section.getByRole('spinbutton', { name: '冷卻時間（分鐘）' })).toBeDisabled()
  await expect(section.getByRole('checkbox').first()).toBeDisabled()
  await expect(section.getByRole('button', { name: '儲存告警設定' })).toHaveCount(0)

  const grace = page.getByRole('spinbutton', { name: '輪替寬限期上限（天）' })
  const broken = { status: 500, json: { errorCode: 'INTERNAL_ERROR' } }
  await page.route('**/api/bff/admin/security-alert-settings', route => route.fulfill(broken))
  await page.reload()
  await expect(section.getByRole('alert')).toContainText('伺服器發生內部錯誤')
  await expect(grace).toBeVisible()

  await page.unroute('**/api/bff/admin/security-alert-settings')
  await page.route('**/api/bff/admin/settings', route => route.fulfill(broken))
  await page.reload()
  await expect(section.getByRole('group')).toHaveCount(5)
  await expect(grace).toHaveCount(0)
})

test.describe('暫停輪替中的金鑰', () => {
  const consumerId = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa'

  async function openKeys(page: Page) {
    await login(page)
    await menu(page).getByRole('link', { name: '金鑰', exact: true }).click()
  }

  /** 用介面的工作階段建立金鑰，需要時再輪替一次。 */
  async function seedKey(page: Page, name: string, rotate: boolean) {
    const headers = { origin: new URL(page.url()).origin }
    const post = async (url: string, data: object) => {
      const response = await page.request.post(`/api/bff/tenants/${tenantId}${url}`, { headers, data })
      expect(response.ok()).toBe(true)
      return response.json()
    }
    const old = await post(`/consumers/${consumerId}/keys`, { name, environment: 'Sandbox', scopes: ['archive:read'] })
    const successor = rotate ? (await post(`/keys/${old.keyId}/rotate`, { gracePeriod: 'PT24H' })).newKey : undefined
    return { old, successor }
  }

  const rowOf = (page: Page, keyId: string) =>
    page.getByTestId('key-row').filter({ has: page.locator(`a[href="/keys/${keyId}"]`) })

  async function confirmSuspend(page: Page) {
    const dialog = page.getByRole('dialog')
    await dialog.getByRole('textbox', { name: '原因' }).fill('金鑰外洩')
    const sent = page.waitForRequest(request => request.method() === 'POST' && request.url().endsWith('/suspend'))
    await dialog.getByRole('button', { name: '確認暫停' }).click()
    const body = (await sent).postDataJSON()
    await expect(dialog).toBeHidden()
    return body
  }

  test('從舊的那把：沒選不能送出，選兩把都暫停', async ({ page }) => {
    await openKeys(page)
    const { old, successor } = await seedKey(page, 'pair-from-old', true)
    await page.getByRole('button', { name: '查詢' }).click()
    await rowOf(page, old.keyId).getByRole('button', { name: '暫停' }).click()

    const dialog = page.getByRole('dialog')
    await expect(dialog).toContainText('這把金鑰正在輪替，另一把仍可使用')
    await expect(dialog).toContainText(`另一把是新的金鑰：${successor.keyPrefix} ${successor.truncatedKey}`)
    await expect(dialog.getByRole('radio', { checked: true })).toHaveCount(0)
    await dialog.getByRole('textbox', { name: '原因' }).fill('金鑰外洩')
    await expect(dialog.getByRole('button', { name: '確認暫停' })).toBeDisabled()
    await dialog.getByRole('radio', { name: '兩把都暫停' }).click()
    expect(await confirmSuspend(page)).toEqual({ reason: '金鑰外洩', includeRotationPair: true })

    await expect(rowOf(page, old.keyId)).toContainText('已暫停')
    await expect(rowOf(page, successor.keyId)).toContainText('已暫停')
  })

  test('選了兩把，但另一把在送出前狀態已改變：明講只停了一把', async ({ page }) => {
    await openKeys(page)
    const { old, successor } = await seedKey(page, 'pair-missed', true)
    await page.getByRole('button', { name: '查詢' }).click()
    await rowOf(page, old.keyId).getByRole('button', { name: '暫停' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByRole('radio', { name: '兩把都暫停' }).click()
    await dialog.getByRole('textbox', { name: '原因' }).fill('金鑰外洩')
    const revoked = await page.request.post(`/api/bff/tenants/${tenantId}/keys/${successor.keyId}/revoke`, {
      headers: { origin: new URL(page.url()).origin }, data: { reason: '別人先處理了' },
    })
    expect(revoked.ok()).toBe(true)
    await dialog.getByRole('button', { name: '確認暫停' }).click()

    await expect(dialog).toContainText('只暫停了這一把')
    await dialog.getByRole('button', { name: '知道了' }).click()
    await expect(dialog).toBeHidden()
    await expect(rowOf(page, old.keyId)).toContainText('已暫停')
    await expect(rowOf(page, successor.keyId)).toContainText('已撤銷')
  })

  test('從新的那把（明細頁）：只暫停這一把', async ({ page }) => {
    await openKeys(page)
    const { old, successor } = await seedKey(page, 'pair-from-new', true)
    await page.getByRole('button', { name: '查詢' }).click()
    await rowOf(page, successor.keyId).getByRole('link', { name: '詳情' }).click()
    await expect(page.getByRole('heading', { level: 1 })).toContainText('pair-from-new')
    await page.getByRole('button', { name: '暫停' }).click()

    const dialog = page.getByRole('dialog')
    await expect(dialog).toContainText(`另一把是舊的金鑰：${old.keyPrefix} ${old.truncatedKey}`)
    await dialog.getByRole('radio', { name: '只暫停這一把' }).click()
    expect(await confirmSuspend(page)).toEqual({ reason: '金鑰外洩', includeRotationPair: false })
    await expect(page.getByRole('button', { name: '恢復' })).toBeVisible()

    await page.getByRole('link', { name: '回金鑰列表' }).click()
    await expect(rowOf(page, old.keyId)).toContainText('輪替中')
  })

  test('沒有輪替時畫面與送出的內容不變', async ({ page }) => {
    await openKeys(page)
    const { old } = await seedKey(page, 'no-pair', false)
    await page.getByRole('button', { name: '查詢' }).click()
    await rowOf(page, old.keyId).getByRole('button', { name: '暫停' }).click()
    expect(await confirmSuspend(page)).toEqual({ reason: '金鑰外洩' })
    await expect(rowOf(page, old.keyId)).toContainText('已暫停')
  })

  test('讀不到另一把時顯示錯誤、不能送出，重試後可選', async ({ page }) => {
    await openKeys(page)
    const { old, successor } = await seedKey(page, 'pair-unreadable', true)
    await page.getByRole('button', { name: '查詢' }).click()
    await page.route(`**/keys/${successor.keyId}`, route => route.fulfill({ status: 500, json: { errorCode: 'INTERNAL_ERROR' } }))
    await rowOf(page, old.keyId).getByRole('button', { name: '暫停' }).click()

    const dialog = page.getByRole('dialog')
    await expect(dialog.getByRole('alert')).toContainText('INTERNAL_ERROR')
    await dialog.getByRole('textbox', { name: '原因' }).fill('金鑰外洩')
    await expect(dialog.getByRole('button', { name: '確認暫停' })).toBeDisabled()
    await page.unroute(`**/keys/${successor.keyId}`)
    await dialog.getByRole('button', { name: '重新整理' }).click()
    await expect(dialog.getByRole('radio')).toHaveCount(2)
  })
})
