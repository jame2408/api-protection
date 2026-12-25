import { expect, test, type Page } from '@playwright/test'
import { login } from './login'

const menu = (page: Page) => page.getByRole('navigation', { name: '主選單' })

async function putSettings(page: Page, change: Record<string, unknown>) {
  const current = await (await page.request.get('/api/bff/admin/settings')).json()
  const { updatedAt: _at, updatedBy: _by, ...editable } = current
  const response = await page.request.put('/api/bff/admin/settings', {
    headers: { origin: new URL(page.url()).origin },
    data: { ...editable, ...change },
  })
  expect(response.status()).toBe(200)
}

const DEFAULTS = {
  maxKeyValidityDaysProduction: 365, maxKeyValidityDaysSandbox: 365,
  keyExpiryNoticeDays: 30, unusedKeyNoticeDays: 90, suspendUnusedKeys: false,
}

test('平台設定：金鑰效期與閒置金鑰，開啟自動暫停前講明風險', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()

  const validity = page.getByRole('group', { name: '金鑰效期' })
  const idle = page.getByRole('group', { name: '閒置金鑰' })
  const production = validity.getByRole('spinbutton', { name: 'Production 金鑰最長效期（天）' })
  await expect(production).toHaveValue('365')
  await expect(validity.getByRole('spinbutton', { name: 'Sandbox 金鑰最長效期（天）' })).toHaveValue('365')
  await expect(validity.getByRole('spinbutton', { name: '到期前幾天通知' })).toHaveValue('30')
  await expect(idle.getByRole('spinbutton', { name: '閒置幾天通知' })).toHaveValue('90')
  const suspend = idle.getByRole('checkbox', { name: '通知後仍未使用就自動暫停' })
  await expect(suspend).not.toBeChecked()
  await expect(idle).toContainText('每月或每季才執行一次')

  const save = page.getByRole('button', { name: '儲存', exact: true })
  await idle.getByRole('spinbutton', { name: '閒置幾天通知' }).fill('3')
  await save.click()
  await expect(page.getByRole('alert')).toContainText('閒置通知天數須為 0，或 7 到 365')

  await idle.getByRole('spinbutton', { name: '閒置幾天通知' }).fill('60')
  await production.fill('180')
  await suspend.click()
  await save.click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('Production 金鑰最長效期（天）：365 → 180')
  await expect(dialog).toContainText('通知後仍未使用就自動暫停：關閉 → 開啟')
  await expect(dialog).toContainText('使用它的服務會中斷')
  await dialog.getByRole('button', { name: '確認儲存' }).click()
  await expect(dialog).toBeHidden()
  await expect(production).toHaveValue('180')
  await expect(suspend).toBeChecked()

  await putSettings(page, DEFAULTS)
})

test('建立金鑰：到期時間依環境上限，每個角色都看得到；讀不到時由後端錯誤碼提示', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await putSettings(page, { maxKeyValidityDaysProduction: 30 })
  await menu(page).getByRole('link', { name: '租戶' }).click()
  await menu(page).getByRole('link', { name: '金鑰', exact: true }).click()
  await page.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name: '示範租戶 Acme' }).click()

  const dialog = page.getByRole('dialog')
  const expires = dialog.getByLabel('到期時間')
  const daysAhead = async () => (Date.parse(await expires.inputValue()) - Date.now()) / 86_400_000
  const open = async () => {
    await page.getByRole('button', { name: '建立金鑰' }).click()
    await dialog.getByRole('combobox', { name: 'Consumer' }).click()
    await page.getByRole('option', { name: 'Order Service' }).click()
    await dialog.getByRole('textbox', { name: '名稱' }).fill('validity-limit')
    await dialog.getByRole('checkbox', { name: 'orders:read' }).click()
    await dialog.getByRole('radio', { name: 'Bearer 金鑰' }).click()
  }
  const chooseProduction = async () => {
    await dialog.getByRole('combobox', { name: '環境' }).click()
    await page.getByRole('option', { name: 'Production' }).click()
  }
  const tooLate = () => {
    const date = new Date(Date.now() + 60 * 86_400_000)
    return new Date(date.getTime() - date.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
  }

  await open()
  await expect(dialog).toContainText('最長 365 天')
  expect(await daysAhead()).toBeGreaterThan(89)
  await chooseProduction()
  await expect(dialog).toContainText('最長 30 天')
  // 沒改過的預設值跟著上限縮短。
  await expect.poll(daysAhead).toBeLessThan(30)
  await expires.fill(tooLate())
  await dialog.getByRole('button', { name: '建立', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText('到期時間最長為 30 天後')
  await page.keyboard.press('Escape')

  await page.getByRole('button', { name: '登出' }).click()
  await login(page)
  await menu(page).getByRole('link', { name: '金鑰', exact: true }).click()
  await open()
  await chooseProduction()
  await expect(dialog).toContainText('最長 30 天')
  await expires.fill(tooLate())
  await dialog.getByRole('button', { name: '建立', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText('到期時間最長為 30 天後')
  await page.keyboard.press('Escape')

  await page.route('**/api/bff/key-policy', route => route.fulfill({ status: 500, json: { errorCode: 'INTERNAL_ERROR' } }))
  await open()
  await chooseProduction()
  await expect(dialog).toContainText('平台可能設定更短的上限')
  await expires.fill(tooLate())
  await dialog.getByRole('button', { name: '建立', exact: true }).click()
  await expect(dialog.getByRole('alert')).toContainText('超過允許的最長有效期')
  await page.keyboard.press('Escape')

  await page.getByRole('button', { name: '登出' }).click()
  await login(page, { role: 'PlatformAdmin' })
  await putSettings(page, DEFAULTS)
})

test('OIDC 模式剛被強制登出時，登入頁說明要等一分鐘', async ({ page }) => {
  await page.route('**/api/auth/session', route => route.fulfill({ json: { user: null, loginMode: 'oidc' } }))
  await page.goto('/login?error=revoked')

  await expect(page.getByText('這個帳號剛被強制登出。請等一分鐘再登入；仍無法登入時請聯絡管理員。')).toBeVisible()
})

test('輪替畫面註明新金鑰沿用原到期日', async ({ page }) => {
  await login(page)
  await menu(page).getByRole('link', { name: '金鑰', exact: true }).click()
  await page.getByTestId('key-row').filter({ hasText: 'rotation-candidate' }).getByRole('button', { name: '輪替' }).click()

  await expect(page.getByRole('dialog')).toContainText('新金鑰沿用原到期日')
})

test('強制登出：安全事件的使用者列與直接輸入識別碼，原因必填', async ({ page }) => {
  await login(page, { role: 'SecurityAdmin' })
  await page.goto('/security-events')
  const sent: unknown[] = []
  page.on('request', (request) => {
    if (request.url().endsWith('/api/bff/admin/users/sign-out')) sent.push(request.postDataJSON())
  })
  const rows = page.getByTestId('security-event')
  const dialog = page.getByRole('dialog')
  const confirm = dialog.getByRole('button', { name: '確認強制登出' })
  // 第一頁沒有帶使用者的事件。
  await expect(rows).toHaveCount(2)
  await expect(rows.getByRole('button', { name: '強制登出' })).toHaveCount(0)

  await page.getByRole('button', { name: '下一頁' }).click()
  await rows.filter({ hasText: 'fake-user' }).getByRole('button', { name: '強制登出' }).click()
  for (const text of ['fake-user', '60 秒', '系統帳號無效', '身分提供者停用帳號']) await expect(dialog).toContainText(text)
  await confirm.click()
  await expect(dialog.getByRole('alert')).toContainText('請填寫原因')
  expect(sent).toEqual([])
  await dialog.getByRole('textbox', { name: '原因' }).fill(' 帳號疑似外洩 ')
  await confirm.click()
  await expect(dialog).toBeHidden()
  await expect(page.getByRole('status').filter({ hasText: '已強制登出 fake-user' })).toBeVisible()

  await page.getByRole('button', { name: '強制登出使用者' }).click()
  await dialog.getByRole('textbox', { name: '原因' }).fill('離職')
  await confirm.click()
  await expect(dialog.getByRole('alert')).toContainText('請填寫使用者識別碼')
  await dialog.getByRole('textbox', { name: '使用者識別碼' }).fill(' someone-else ')
  await confirm.click()
  await expect(dialog).toBeHidden()

  expect(sent).toEqual([
    { subject: 'fake-user', reason: '帳號疑似外洩' },
    { subject: 'someone-else', reason: '離職' },
  ])
})

test('強制登出：告警的使用者列有入口，其他對象沒有', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await menu(page).getByRole('link', { name: '安全告警' }).click()
  const open = page.getByRole('region', { name: '未處理' })
  await expect(open.getByTestId('security-alert').first()).toBeVisible()

  await expect(open.getByTestId('security-alert').filter({ hasText: '來源 IP' }).first()
    .getByRole('button', { name: '強制登出' })).toHaveCount(0)
  await open.getByTestId('security-alert').filter({ hasText: '使用者 fake-user' })
    .getByRole('button', { name: '強制登出' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('textbox', { name: '原因' }).fill('跨租戶嘗試')
  await dialog.getByRole('button', { name: '確認強制登出' }).click()

  await expect(dialog).toBeHidden()
  await expect(page.getByRole('status').filter({ hasText: '已強制登出 fake-user' })).toBeVisible()
})

test('系統帳號的事件列沒有強制登出；新事件類型與原因有中文', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  const event = (eventId: string, type: string, reason: string, role: string) => ({
    eventId, type, reason, role, subject: eventId, count: 1,
    firstSeenAt: '2026-01-01T00:00:00Z', lastSeenAt: '2026-01-01T00:00:00Z',
  })
  await page.route('**/api/bff/admin/security-events**', route => route.fulfill({
    json: {
      data: [
        event('a', 'TOKEN_REJECTED', 'signed_out', 'TenantAdmin'),
        event('b', 'AUDIT_ACCESSED', 'audit', 'SecurityAdmin'),
        event('c', 'AUDIT_ACCESSED', 'export', 'SecurityAdmin'),
        event('d', 'AUDIT_ACCESSED', 'security_events', 'SecurityAdmin'),
        event('e', 'ROLE_DENIED', 'role', 'KeyValidator'),
      ],
      pagination: { nextCursor: null, hasMore: false },
    },
  }))
  await menu(page).getByRole('link', { name: '安全事件' }).click()

  const rows = page.getByTestId('security-event')
  await expect(rows.nth(0)).toContainText('已被強制登出')
  await expect(rows.nth(1)).toContainText('讀取稽核與安全紀錄')
  await expect(rows.nth(1)).toContainText('查詢稽核紀錄')
  await expect(rows.nth(2)).toContainText('下載稽核匯出檔')
  await expect(rows.nth(3)).toContainText('查詢安全事件')
  await expect(rows.nth(0).getByRole('button', { name: '強制登出' })).toBeVisible()
  await expect(rows.nth(4).getByRole('button', { name: '強制登出' })).toHaveCount(0)
})

test('平台設定：pepper 更換進度的各種狀態，讀取失敗不影響設定表單', async ({ page }) => {
  const tenants = [{ tenantId: '11111111-1111-4111-8111-111111111111', keys: 2 }, { tenantId: 'gone-tenant', keys: 1 }]
  let usage: { status?: number, json: unknown } | undefined
  await page.route('**/api/bff/admin/pepper-usage', route => usage ? route.fulfill(usage) : route.fallback())
  await login(page, { role: 'SecurityAdmin' })
  await menu(page).getByRole('link', { name: '平台設定' }).click()

  const section = page.getByRole('region', { name: 'Pepper 更換進度' })
  await expect(section).toContainText('目前沒有在更換')

  usage = { json: { previousPepperConfigured: true, keysNotOnCurrentPepper: 3, tenants } }
  await page.reload()
  await expect(section).toContainText('還有 3 把金鑰停在舊的 pepper')
  await expect(section.getByRole('listitem')).toHaveText(['示範租戶 Acme：2 把', 'gone-tenant：1 把'])
  await expect(section).toContainText('請各租戶重建或輪替金鑰；歸零後移除 PreviousPepper 並重啟')
  await expect(section).not.toContainText('驗證不過')

  usage = { json: { previousPepperConfigured: true, keysNotOnCurrentPepper: 0, tenants: [] } }
  await page.reload()
  await expect(section).toContainText('可以移除 PreviousPepper 並重啟')

  usage = { json: { previousPepperConfigured: false, keysNotOnCurrentPepper: 3, tenants } }
  await page.reload()
  await expect(section).toContainText('這 3 把金鑰現在驗證不過')
  await expect(section).toContainText('或是加長格式之前建立的金鑰，需要重新建立')
  await expect(section.getByRole('listitem')).toHaveCount(2)

  usage = { status: 500, json: { errorCode: 'INTERNAL_ERROR' } }
  await page.reload()
  await expect(section.getByRole('alert')).toContainText('伺服器發生內部錯誤')
  await expect(page.getByRole('spinbutton', { name: '輪替寬限期上限（天）' })).toBeVisible()
})
