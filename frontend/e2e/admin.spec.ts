import { expect, test, type Page } from '@playwright/test'
import { fakeToken } from '../test/fake-token'
import { login, tenantId } from './login'

const RAW_KEY = 'NOTAREALKEY'

/** JWT 的任何一段都不得出現在 HTML、Web Storage、document.cookie、URL 或 session 端點。 */
async function expectTokenHidden(page: Page, token: string) {
  const html = await (await page.request.get(page.url())).text()
  const session = await (await page.request.get('/api/auth/session')).text()
  const visible = await page.evaluate(() => [
    document.documentElement.outerHTML,
    JSON.stringify(localStorage),
    JSON.stringify(sessionStorage),
    document.cookie,
    location.href,
  ].join('\n'))

  const [header, payload] = token.split('.') as [string, string]
  for (const secret of [token, header, payload, 'FAKE-SIGNATURE']) {
    expect(`${html}\n${session}\n${visible}`).not.toContain(secret)
  }
}

test('登入後 token 不在瀏覽器可讀處，登出即失效', async ({ page, context }) => {
  const token = await login(page)
  await expect(page.getByTestId('session-role')).toHaveText('租戶管理員')
  await expectTokenHidden(page, token)

  const [cookie] = await context.cookies()
  expect(cookie).toMatchObject({ name: '__Host-apikm_session', path: '/', httpOnly: true, sameSite: 'Strict', secure: true })
  expect(cookie!.value).not.toContain(token.split('.')[1])

  const copied = await context.cookies()
  await page.getByRole('button', { name: '登出' }).click()
  await expect(page).toHaveURL(/\/login/)
  expect((await page.request.get('/api/bff/scopes')).status()).toBe(401)
  await expect(page.getByText('伺服器沒有確認')).toHaveCount(0)

  // 登出前被複製走的 cookie。
  await context.addCookies(copied)
  const stolen = await page.request.get('/api/bff/scopes')
  expect(stolen.status()).toBe(401)
  expect(await stolen.json()).toMatchObject({ errorCode: 'TOKEN_REVOKED' })

  await page.getByRole('textbox', { name: 'JWT' }).fill(token)
  await page.getByRole('button', { name: '登入' }).click()
  await expect(page.getByRole('alert')).toContainText('這個權杖已經登出，請取得新的權杖')
})

test('使用中權杖被作廢：回登入頁', async ({ page, context }) => {
  await login(page)
  const copied = await context.cookies()
  await page.getByRole('button', { name: '登出' }).click()
  await expect(page).toHaveURL(/\/login/)
  // 另一個分頁還拿著同一份工作階段。
  await context.addCookies(copied)
  await page.goto('/keys')
  await expect(page).toHaveURL(/\/login\?expired=1/)
})

test('作廢失敗：仍完成登出，登入頁提示一次', async ({ page }) => {
  await login(page, { sub: 'fake-revoke-down' })
  await page.getByRole('button', { name: '登出' }).click()
  await expect(page).toHaveURL(/\/login$/)
  const notice = page.getByRole('alert').filter({ hasText: '伺服器沒有確認' })
  await expect(notice).toContainText('這個瀏覽器已登出')
  await expect(notice).toContainText('請通知資安人員')
  expect((await page.request.get('/api/bff/scopes')).status()).toBe(401)

  await page.reload()
  await expect(page.getByRole('textbox', { name: 'JWT' })).toBeVisible()
  await expect(notice).toHaveCount(0)
})

test('作廢失敗的提示撐得過整頁導覽（OIDC 登出）', async ({ page }) => {
  await login(page, { sub: 'fake-revoke-down' })
  // 假後端沒有 IdP：讓登出回應帶 next，走整頁導覽那條路。
  await page.route('**/api/auth/logout', async (route) => {
    const response = await route.fetch()
    await route.fulfill({ response, json: { ...await response.json(), next: '/login?from=idp' } })
  })
  await page.getByRole('button', { name: '登出' }).click()
  await expect(page).toHaveURL(/from=idp/)
  await expect(page.getByRole('alert').filter({ hasText: '伺服器沒有確認' })).toBeVisible()
})

test('建立金鑰：完整金鑰只顯示一次，關閉後頁面不再含有它', async ({ page }) => {
  const token = await login(page)
  await page.getByRole('link', { name: '金鑰', exact: true }).click()
  await page.getByRole('button', { name: '建立金鑰' }).click()

  const form = page.getByRole('dialog')
  await form.getByRole('button', { name: '建立', exact: true }).click()
  await expect(form.getByRole('alert')).toContainText('請選擇 Consumer')

  await form.getByRole('combobox', { name: 'Consumer' }).click()
  await page.getByRole('option', { name: 'Order Service' }).click()
  await form.getByRole('textbox', { name: '名稱' }).fill('e2e-key')
  await form.getByRole('checkbox', { name: 'orders:read' }).click()
  await form.getByRole('radio', { name: 'Bearer 金鑰' }).click()
  await form.getByRole('button', { name: '建立', exact: true }).click()

  const secret = page.getByTestId('secret-dialog')
  await expect(secret.getByTestId('raw-key')).toContainText(RAW_KEY)
  await expect(secret).toContainText('金鑰只會顯示這一次')
  await expect(secret).toContainText('Authorization: Bearer $API_KEY')
  await expect(secret).toContainText('不要把金鑰提交到 Git')

  // 按 Esc 不得關閉。
  await page.keyboard.press('Escape')
  await expect(secret).toBeVisible()

  await secret.getByRole('button', { name: '我已保存，關閉' }).click()
  await expect(secret).toBeHidden()
  await expect(page.getByTestId('key-row').filter({ hasText: 'e2e-key' })).toBeVisible()

  const leftovers = await page.evaluate(() => [
    document.documentElement.outerHTML, JSON.stringify(localStorage), JSON.stringify(sessionStorage),
    JSON.stringify((window as unknown as { __NUXT__?: unknown }).__NUXT__ ?? null),
  ].join('\n'))
  expect(leftovers).not.toContain(RAW_KEY)
  await expectTokenHidden(page, token)
})

test('撤銷需要原因與二次確認', async ({ page }) => {
  await login(page)
  await page.getByRole('link', { name: '金鑰', exact: true }).click()
  const row = page.getByTestId('key-row').filter({ hasText: 'order-service-production-key' })
  await row.getByRole('button', { name: '撤銷' }).click()

  const dialog = page.getByRole('dialog')
  const confirm = dialog.getByRole('button', { name: '確認撤銷' })
  await expect(confirm).toBeDisabled()
  await dialog.getByRole('checkbox', { name: '我了解撤銷無法復原' }).click()
  await confirm.click()
  await expect(dialog.getByRole('alert')).toContainText('請填寫原因')

  await dialog.getByRole('textbox', { name: '原因' }).fill('金鑰外洩（測試）')
  await confirm.click()
  await expect(dialog).toBeHidden()
  await expect(row).toContainText('已撤銷')
  await expect(row.getByRole('button', { name: '撤銷' })).toHaveCount(0)
})

test('API 錯誤顯示中文訊息與 traceId', async ({ page }) => {
  await login(page)
  await page.getByRole('link', { name: '金鑰', exact: true }).click()
  const row = page.getByTestId('key-row').filter({ hasText: 'legacy-integration' })
  await row.getByRole('button', { name: '恢復' }).click()
  await page.getByRole('dialog').getByRole('button', { name: '確認恢復' }).click()

  await expect(page.getByRole('dialog').getByRole('alert')).toContainText('目前的狀態不允許這個操作')
  await expect(page.getByRole('dialog').getByRole('alert')).toContainText('fake-trace-id')
})

test('BFF 擋下未登入、跨來源與清單外的請求，並帶安全標頭', async ({ page, baseURL }) => {
  const document = await page.goto('/login')
  const headers = document!.headers()
  expect(headers['content-security-policy']).toMatch(/script-src 'self' 'nonce-[^']+'/)
  expect(headers['content-security-policy']).toContain('frame-ancestors \'none\'')
  expect(headers['x-frame-options']).toBe('DENY')
  expect(headers['x-content-type-options']).toBe('nosniff')

  const evil = await page.request.post('/api/auth/login', {
    headers: { origin: 'https://evil.example.test' }, data: { token: fakeToken() },
  })
  expect(evil.status()).toBe(403)

  await login(page)
  // BFF 把 socket 對端接在用戶端自填值之後。
  const scopes = await page.request.get('/api/bff/scopes', { headers: { 'x-forwarded-for': '198.51.100.1' } })
  expect((await scopes.json()).forwardedFor).toMatch(/^198\.51\.100\.1, (127\.0\.0\.1|::1)$/)
  const own = { origin: baseURL! }
  expect((await page.request.post(`/api/bff/tenants/${tenantId}/keys/x/revoke`, { data: { reason: 'r' } })).status()).toBe(403)
  expect((await page.request.post('/api/bff/internal/security/leaked-keys', { headers: own, data: {} })).status()).toBe(404)
  expect((await page.request.get('/api/bff/openapi/v1.json')).status()).toBe(404)
})

test('Consumer 只看到自己的金鑰頁面', async ({ page }) => {
  await login(page, { role: 'Consumer', consumerId: '22222222-2222-4222-8222-222222222222' })
  const nav = page.getByRole('navigation', { name: '主選單' })
  await expect(nav.getByRole('link')).toHaveText(['總覽', '金鑰', '團隊', '存取授權'])

  await page.goto('/audit')
  await expect(page).toHaveURL(/\/$/)
})

test('API 回 401 時導回登入頁', async ({ page }) => {
  await login(page)
  await page.route('**/api/bff/**', route => route.fulfill({ status: 401, json: { errorCode: 'UNAUTHORIZED' } }))
  await page.goto('/keys')

  await expect(page).toHaveURL(/\/login/)
  await expect(page.getByText('登入已失效，請重新登入。')).toBeVisible()
})

test('輪替金鑰同樣只顯示一次', async ({ page }) => {
  await login(page)
  await page.getByRole('link', { name: '金鑰', exact: true }).click()
  const row = page.getByTestId('key-row').filter({ hasText: 'rotation-candidate' }).first()
  await row.getByRole('button', { name: '輪替' }).click()
  await page.getByRole('dialog').getByRole('button', { name: '確認輪替' }).click()

  const secret = page.getByTestId('secret-dialog')
  await expect(secret.getByTestId('raw-key')).toContainText(RAW_KEY)
  await secret.getByRole('button', { name: '我已保存，關閉' }).click()
  await expect(secret).toBeHidden()
  expect(await page.content()).not.toContain(RAW_KEY)
})

test('稽核匯出：要求、查狀態、下載', async ({ page }) => {
  await login(page)
  await page.getByRole('link', { name: '稽核' }).click()
  await page.getByLabel('匯出起始時間').fill('2026-01-01T00:00')
  await page.getByLabel('匯出結束時間').fill('2026-02-01T00:00')
  await page.getByRole('button', { name: '要求匯出' }).click()
  await expect(page.getByText('處理中')).toBeVisible()

  await page.getByRole('button', { name: '查狀態' }).click()
  const download = page.waitForEvent('download')
  await page.getByRole('link', { name: '下載' }).click()
  expect((await download).suggestedFilename()).toBe('audit-exp-fake-0001.csv')
})

test('平台角色能查平台層級的稽核，租戶角色看不到這個選項', async ({ page, context }) => {
  await login(page, { role: 'SecurityAdmin' })
  await page.goto('/audit')
  await page.getByLabel('紀錄範圍').click()
  await page.getByRole('option', { name: /^平台/ }).click()
  await expect(page.getByRole('listitem').filter({ hasText: '修改平台設定' })).toBeVisible()

  await context.clearCookies()
  await login(page)
  await page.goto('/audit')
  await expect(page.getByLabel('操作類型')).toBeVisible()
  await expect(page.getByLabel('紀錄範圍')).toHaveCount(0)
})

test('API 不接受的 token 與 System 角色無法登入', async ({ page }) => {
  await page.goto('/login')
  const box = page.getByRole('textbox', { name: 'JWT' })
  await box.fill(fakeToken().replace('FAKE-SIGNATURE-NOT-A-REAL-TOKEN', 'WRONG-FAKE-SIGNATURE'))
  await page.getByRole('button', { name: '登入' }).click()
  await expect(page.getByRole('alert').first()).toContainText('這個 token 無法使用')

  await box.fill(fakeToken({ role: 'System' }))
  await page.getByRole('button', { name: '登入' }).click()
  await expect(page.getByRole('alert').first()).toContainText('這個角色不能使用管理介面')
  expect(await page.context().cookies()).toEqual([])
})

test('SecurityAdmin 唯讀檢視 Consumer、金鑰詳情與策略', async ({ page }) => {
  await login(page, { role: 'SecurityAdmin', tenantId: undefined })
  await page.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name: '示範租戶 Acme' }).click()

  await page.getByRole('link', { name: 'Consumer', exact: true }).click()
  await expect(page.getByText('Order Service', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: '註冊 Consumer' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: '編輯' })).toHaveCount(0)

  await page.getByRole('link', { name: '金鑰', exact: true }).first().click()
  await expect(page.getByRole('combobox', { name: 'Consumer' })).toBeVisible()
  const row = page.getByTestId('key-row').filter({ hasText: 'reporting-batch' })
  await expect(row).toContainText('Consumer Order Service')
  await expect(page.getByRole('button', { name: '建立金鑰' })).toHaveCount(0)

  await row.getByRole('link', { name: '詳情' }).click()
  await expect(page.getByRole('heading', { name: /reporting-batch/ })).toBeVisible()
  await expect(page.getByTestId('policy-readonly')).toContainText('192.168.1.0/24')
  await expect(page.getByRole('button', { name: /儲存/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: '輪替' })).toHaveCount(0)
})
