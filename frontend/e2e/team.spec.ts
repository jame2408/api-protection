// 假 API 的狀態跨測試延續，這裡的案例依序執行。
import { expect, test, type Page } from '@playwright/test'
import { login, tenantId } from './login'

const orderConsumerId = '22222222-2222-4222-8222-222222222222'

test.describe.configure({ mode: 'serial' })

const nav = (page: Page, name: string) =>
  page.getByRole('navigation', { name: '主選單' }).getByRole('link', { name, exact: true }).click()

async function openGrant(page: Page) {
  await nav(page, '存取授權')
  await page.getByTestId('grant-row').filter({ hasText: 'orders' }).getByRole('link', { name: '詳情' }).click()
  await expect(page.getByRole('heading', { name: /orders/ })).toBeVisible()
}

test('識別碼可查；註冊團隊、登錄 scope、改管理者', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write'])
  await login(page)
  await expect(page.getByTestId('session-sub')).toHaveText('fake-user')
  await page.getByRole('button', { name: '複製我的識別碼' }).click()
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe('fake-user')

  await nav(page, '團隊')
  await page.getByRole('button', { name: '註冊團隊' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('textbox', { name: '名稱' }).fill('orders')
  await form.getByRole('combobox', { name: 'Consumer' }).click()
  // 已屬於團隊的 Consumer 不在選項內。
  await expect(page.getByRole('option', { name: 'Payment Service' })).toHaveCount(0)
  await page.getByRole('option', { name: 'Order Service' }).click()
  await form.getByRole('button', { name: '儲存' }).click()
  await expect(form.getByRole('alert')).toContainText('至少要有一位管理者')
  await form.getByRole('button', { name: '加入我自己' }).click()
  await form.getByRole('button', { name: '儲存' }).click()
  await expect(form).toBeHidden()

  await page.getByTestId('team-row').filter({ hasText: 'orders' }).getByRole('link', { name: '詳情' }).click()
  await expect(page.getByTestId('team-admins')).toContainText('fake-user')

  await page.getByRole('button', { name: '登錄 scope' }).click()
  await form.getByRole('textbox', { name: 'scope 名稱' }).fill('Orders')
  await form.getByRole('button', { name: '登錄' }).click()
  await expect(form.getByRole('alert')).toContainText('resource:action')
  await form.getByRole('textbox', { name: 'scope 名稱' }).fill('orders:export')
  await form.getByRole('button', { name: '登錄' }).click()
  await expect(form).toBeHidden()
  await expect(page.getByTestId('team-scopes').getByRole('listitem').filter({ hasText: 'orders:export' }))
    .toContainText('待核可')
  // 待核可的 scope 不能拿來建立金鑰。
  const assignable = (await (await page.request.get('/api/bff/scopes')).json()).data
  expect(assignable.map((s: { name: string }) => s.name)).not.toContain('orders:export')

  await page.getByRole('button', { name: '編輯管理者' }).click()
  await form.getByRole('textbox', { name: '管理者識別碼' }).fill('fake-user\nalice')
  await form.getByRole('button', { name: '儲存' }).click()
  await expect(form).toBeHidden()
  await expect(page.getByTestId('team-admins')).toContainText('alice')
  await expect(page.getByRole('button', { name: /指派/ })).toHaveCount(0)
  // TenantAdmin 看不到 scope 管理。
  await expect(page.getByRole('link', { name: 'Scope' })).toHaveCount(0)
  await page.goto('/scopes')
  await expect(page).toHaveURL(/\/$/)
})

const platform = { role: 'PlatformAdmin', tenantId: undefined }
const scopeRow = (page: Page, name: string) => page.getByTestId('scope-row').filter({ hasText: name })

async function showScopes(page: Page, view: '待核可' | '無主' | '已指派') {
  await page.getByRole('combobox', { name: '清單' }).click()
  await page.getByRole('option', { name: view }).click()
}

async function chooseTeam(page: Page, team: string) {
  const form = page.getByRole('dialog')
  await form.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name: '示範租戶 Acme' }).click()
  await form.getByRole('combobox', { name: '團隊' }).click()
  await page.getByRole('option', { name: team, exact: true }).click()
}

/** 以目前工作階段經 BFF 寫入，省去與本案例無關的點擊。 */
async function post(page: Page, baseURL: string, path: string, data?: object) {
  const response = await page.request.post(`/api/bff${path}`, { headers: { origin: baseURL }, data })
  expect(response.ok(), path).toBe(true)
  return response.json()
}

test('PlatformAdmin 核可與拒絕待核可的 scope', async ({ page, baseURL }) => {
  await login(page, platform)
  const teams = await (await page.request.get(`/api/bff/tenants/${tenantId}/teams`)).json()
  const orders = teams.data.find((t: { name: string }) => t.name === 'orders')
  await post(page, baseURL!, `/tenants/${tenantId}/teams/${orders.teamId}/scopes`, { name: 'orders:purge' })

  await nav(page, 'Scope')
  await expect(scopeRow(page, 'orders:export')).toContainText('orders')
  await expect(scopeRow(page, 'orders:export')).toContainText('示範租戶 Acme')
  await scopeRow(page, 'orders:export').getByRole('button', { name: '核可' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('button', { name: '確認核可' }).click()
  await expect(form).toBeHidden()
  await expect(scopeRow(page, 'orders:export')).toHaveCount(0)

  await scopeRow(page, 'orders:purge').getByRole('button', { name: '拒絕' }).click()
  await form.getByRole('button', { name: '確認拒絕' }).click()
  await expect(form.getByRole('alert')).toContainText('請填寫原因')
  await form.getByRole('textbox', { name: '原因' }).fill('名稱與其他系統相同')
  await form.getByRole('button', { name: '確認拒絕' }).click()
  await expect(form).toBeHidden()
  await expect(page.getByText('沒有符合條件的 scope。')).toBeVisible()

  await showScopes(page, '已指派')
  await expect(scopeRow(page, 'orders:export')).toContainText('已核可')
  await expect(scopeRow(page, 'orders:purge')).toHaveCount(0)
})

test('指派無主 scope；會影響既有金鑰時要再次確認；收回', async ({ page }) => {
  await login(page, platform)
  await nav(page, 'Scope')
  await showScopes(page, '無主')
  const form = page.getByRole('dialog')

  await scopeRow(page, 'orders:write').getByRole('button', { name: '指派' }).click()
  await form.getByRole('button', { name: '確認指派' }).click()
  await expect(form.getByRole('alert')).toContainText('請選擇團隊')
  // 用到 orders:write 的金鑰都屬於 orders 團隊的 Consumer，直接成功。
  await chooseTeam(page, 'orders')
  await form.getByRole('button', { name: '確認指派' }).click()
  await expect(form).toBeHidden()
  await expect(scopeRow(page, 'orders:write')).toHaveCount(0)

  await scopeRow(page, 'orders:read').getByRole('button', { name: '指派' }).click()
  await chooseTeam(page, 'payments')
  await form.getByRole('button', { name: '確認指派' }).click()
  const warning = form.getByTestId('scope-in-use')
  await expect(warning).toContainText(/\d+ 把金鑰/)
  await expect(warning).toContainText(/\d+ 個租戶/)
  const force = form.getByRole('button', { name: '仍要執行' })
  await expect(force).toBeDisabled()
  await form.getByRole('checkbox', { name: '我了解這些金鑰之後無法照原樣輪替' }).click()
  await force.click()
  await expect(form).toBeHidden()
  await expect(scopeRow(page, 'orders:read')).toHaveCount(0)

  await showScopes(page, '已指派')
  await expect(scopeRow(page, 'orders:read')).toContainText('payments')
  await scopeRow(page, 'orders:read').getByRole('button', { name: '收回' }).click()
  await expect(form).toContainText('停用')
  await expect(form).toContainText('既有金鑰仍有效')
  await form.getByRole('button', { name: '確認收回' }).click()
  await expect(warning).toContainText(/\d+ 把金鑰/)
  await form.getByRole('checkbox', { name: '我了解停用後這些金鑰仍有效，但無法照原樣輪替' }).click()
  await force.click()
  await expect(form).toBeHidden()

  await showScopes(page, '已停用')
  const disabled = scopeRow(page, 'orders:read')
  await expect(disabled).toContainText('已停用')
  await expect(disabled.getByRole('button', { name: '指派' })).toBeVisible()
  await expect(disabled.getByRole('button', { name: '拒絕' })).toHaveCount(0)
  await disabled.getByRole('button', { name: '開放給所有租戶' }).click()
  await expect(form).toContainText('所有租戶都能使用')
  await form.getByRole('button', { name: '確認開放' }).click()
  await expect(form).toBeHidden()
  await showScopes(page, '無主')
  await expect(scopeRow(page, 'orders:read')).toBeVisible()
})

test('申請、核准、申請修改、審核修改', async ({ page }) => {
  await login(page)
  await nav(page, '存取授權')
  await page.getByRole('button', { name: '申請存取' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('combobox', { name: '使用方團隊' }).click()
  await page.getByRole('option', { name: 'orders' }).click()
  await form.getByRole('combobox', { name: '提供方團隊' }).click()
  await expect(page.getByRole('option', { name: 'orders' })).toHaveCount(0)
  await page.getByRole('option', { name: 'payments' }).click()
  await form.getByRole('checkbox', { name: 'payments:read' }).click()
  await form.getByRole('textbox', { name: '申請理由' }).fill('結帳需要查付款狀態')
  await form.getByRole('button', { name: '送出申請' }).click()
  await expect(form).toBeHidden()

  await openGrant(page)
  await expect(page.getByTestId('grant-status')).toHaveText('待審核')
  await page.getByRole('button', { name: '核准', exact: true }).click()
  await form.getByRole('button', { name: '確認核准' }).click()
  await expect(page.getByTestId('grant-status')).toHaveText('生效中')

  await page.getByRole('button', { name: '申請修改' }).click()
  await form.getByRole('checkbox', { name: 'payments:refund' }).click()
  await form.getByRole('button', { name: '送出修改' }).click()
  await expect(form).toBeHidden()
  const diff = page.getByTestId('pending-diff')
  await expect(diff).toContainText('新增 payments:refund')
  await expect(diff).toContainText('保留 payments:read')

  await page.getByRole('button', { name: '核准修改' }).click()
  await form.getByRole('button', { name: '確認核准修改' }).click()
  await expect(diff).toBeHidden()
  await expect(page.getByTestId('grant-scopes')).toContainText('payments:refund')
})

test('停用無主的 scope', async ({ page }) => {
  await login(page, { role: 'PlatformAdmin' })
  await page.goto('/scopes')
  await page.getByLabel('清單').click()
  await page.getByRole('option', { name: '無主' }).click()
  await scopeRow(page, 'legacy:read').getByRole('button', { name: '停用' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('button', { name: '確認停用' }).click()
  await expect(form).toBeHidden()

  await page.getByLabel('清單').click()
  await page.getByRole('option', { name: '已停用' }).click()
  await expect(scopeRow(page, 'legacy:read')).toContainText('已停用')
})

test('在授權下建立金鑰、輪替改授權、收回後金鑰撤銷', async ({ page }) => {
  await login(page)
  await nav(page, '金鑰')
  const form = page.getByRole('dialog')

  // 無授權的舊金鑰帶著別隊的 scope：不選授權就輪替會被拒。
  const legacy = page.getByTestId('key-row').filter({ hasText: 'legacy-payments' })
  await legacy.getByRole('button', { name: '輪替' }).click()
  await expect(form.getByRole('combobox', { name: '授權' })).toBeVisible()
  await form.getByRole('button', { name: '確認輪替' }).click()
  await expect(form.getByRole('alert')).toContainText('需要另一個團隊的授權')
  await form.getByRole('combobox', { name: '授權' }).click()
  await page.getByRole('option', { name: /payments/ }).click()
  await form.getByRole('button', { name: '確認輪替' }).click()
  await page.getByTestId('secret-dialog').getByRole('button', { name: '我已保存，關閉' }).click()

  await page.getByRole('button', { name: '建立金鑰' }).click()
  await form.getByRole('combobox', { name: 'Consumer' }).click()
  await page.getByRole('option', { name: 'Order Service' }).click()
  await form.getByRole('textbox', { name: '名稱' }).fill('granted-key')
  await form.getByRole('checkbox', { name: 'orders:read' }).click()
  await form.getByRole('combobox', { name: '授權' }).click()
  await page.getByRole('option', { name: /payments/ }).click()
  // 選了授權後只能挑授權內的 scope，先前勾的也清掉。
  await expect(form.getByRole('checkbox', { name: 'orders:read' })).toHaveCount(0)
  await form.getByRole('checkbox', { name: 'payments:read' }).click()
  await form.getByRole('radio', { name: 'Bearer 金鑰' }).click()
  await form.getByRole('button', { name: '建立', exact: true }).click()
  await page.getByTestId('secret-dialog').getByRole('button', { name: '我已保存，關閉' }).click()

  await page.getByTestId('key-row').filter({ hasText: 'granted-key' }).getByRole('link', { name: '詳情' }).click()
  await page.getByRole('link', { name: '查看授權' }).click()
  await expect(page.getByTestId('grant-status')).toHaveText('生效中')

  await page.getByRole('button', { name: '收回授權' }).click()
  await expect(form).toContainText('立即撤銷這筆授權下的所有金鑰')
  await expect(form).toContainText('沒有掛授權的舊金鑰不會被撤銷')
  const confirm = form.getByRole('button', { name: '確認收回' })
  await expect(confirm).toBeDisabled()
  await form.getByRole('checkbox', { name: '我了解底下的金鑰會立即失效' }).click()
  await confirm.click()
  await expect(form.getByRole('alert')).toContainText('請填寫原因')
  await form.getByRole('textbox', { name: '原因' }).fill('資安事件（測試）')
  await confirm.click()
  await expect(form).toBeHidden()
  await expect(page.getByTestId('grant-status')).toHaveText('已收回')
  await expect(page.getByRole('button', { name: '收回授權' })).toHaveCount(0)

  await nav(page, '金鑰')
  await expect(page.getByTestId('key-row').filter({ hasText: 'granted-key' })).toContainText('已撤銷')
})

test('拒絕需要原因；不在名單的 Consumer 與 SecurityAdmin 看不到審核按鈕', async ({ page }) => {
  await login(page)
  await nav(page, '存取授權')
  await page.getByRole('button', { name: '申請存取' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('combobox', { name: '使用方團隊' }).click()
  await page.getByRole('option', { name: 'orders' }).click()
  await form.getByRole('combobox', { name: '提供方團隊' }).click()
  await page.getByRole('option', { name: 'payments' }).click()
  await form.getByRole('checkbox', { name: 'payments:read' }).click()
  await form.getByRole('textbox', { name: '申請理由' }).fill('再次申請')
  await form.getByRole('button', { name: '送出申請' }).click()
  await expect(form).toBeHidden()

  await page.context().clearCookies()
  await login(page, { sub: 'outsider', role: 'Consumer', consumerId: orderConsumerId })
  await nav(page, '存取授權')
  await expect(page.getByRole('button', { name: '申請存取' })).toHaveCount(0)
  await page.getByTestId('grant-row').filter({ hasText: '待審核' }).getByRole('link', { name: '詳情' }).click()
  await expect(page.getByTestId('grant-status')).toHaveText('待審核')
  await expect(page.getByRole('button', { name: /核准|拒絕|收回/ })).toHaveCount(0)

  await page.context().clearCookies()
  await login(page, { sub: 'security', role: 'SecurityAdmin', tenantId: undefined })
  await page.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name: '示範租戶 Acme' }).click()
  await nav(page, '存取授權')
  await page.getByTestId('grant-row').filter({ hasText: '待審核' }).getByRole('link', { name: '詳情' }).click()
  await expect(page.getByTestId('grant-status')).toHaveText('待審核')
  await expect(page.getByRole('button', { name: /核准|拒絕|收回/ })).toHaveCount(0)

  await page.context().clearCookies()
  await login(page)
  await nav(page, '存取授權')
  await page.getByRole('combobox', { name: '狀態' }).click()
  await page.getByRole('option', { name: '待審核' }).click()
  await expect(page.getByTestId('grant-row')).toHaveCount(1)
  await page.getByRole('combobox', { name: '範圍' }).click()
  await page.getByRole('option', { name: '我提供的' }).click()
  await expect(page.getByTestId('grant-row')).toHaveCount(1)
  await page.getByTestId('grant-row').getByRole('link', { name: '詳情' }).click()
  await page.getByRole('button', { name: '拒絕', exact: true }).click()
  await form.getByRole('button', { name: '確認拒絕' }).click()
  await expect(form.getByRole('alert')).toContainText('請填寫原因')
  await form.getByRole('textbox', { name: '原因' }).fill('用途不明')
  await form.getByRole('button', { name: '確認拒絕' }).click()
  await expect(page.getByTestId('grant-status')).toHaveText('已拒絕')
  await expect(page.getByText('用途不明')).toBeVisible()
})

test('生效中授權包含的 scope 不能轉移或收回；SecurityAdmin 唯讀', async ({ page, baseURL }) => {
  await login(page)
  const teams = await (await page.request.get(`/api/bff/tenants/${tenantId}/teams`)).json()
  const id = (name: string) => teams.data.find((t: { name: string }) => t.name === name).teamId
  const grant = await post(page, baseURL!, `/tenants/${tenantId}/teams/${id('orders')}/access-requests`,
    { providerTeamId: id('payments'), scopes: ['payments:refund'], justification: '測試用' })
  await post(page, baseURL!, `/tenants/${tenantId}/access-grants/${grant.grantId}/approve`)

  await page.context().clearCookies()
  await login(page, platform)
  await nav(page, 'Scope')
  await showScopes(page, '已指派')
  const form = page.getByRole('dialog')
  await scopeRow(page, 'payments:refund').getByRole('button', { name: '收回' }).click()
  await form.getByRole('button', { name: '確認收回' }).click()
  await expect(form.getByRole('alert')).toContainText('先修改或收回授權')
  await expect(form.getByTestId('scope-in-use')).toHaveCount(0)
  await form.getByRole('button', { name: '取消' }).click()

  await scopeRow(page, 'payments:refund').getByRole('button', { name: '轉移' }).click()
  await chooseTeam(page, 'orders')
  await form.getByRole('button', { name: '確認轉移' }).click()
  await expect(form.getByRole('alert')).toContainText('先修改或收回授權')

  await page.context().clearCookies()
  await login(page, { sub: 'security', role: 'SecurityAdmin', tenantId: undefined })
  await nav(page, 'Scope')
  await showScopes(page, '已指派')
  await expect(scopeRow(page, 'payments:refund')).toBeVisible()
  await expect(page.getByTestId('scope-row').getByRole('button')).toHaveCount(0)
})
