// 對真後端跑的冒煙流程（npm run test:e2e:live）。會建立真的資料。
// 失敗訊息不得帶出 token 或金鑰：token 不經 fill()（會進 call log），比對只用布林值。
import { randomBytes } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'

const token = process.env.E2E_ADMIN_TOKEN ?? ''
const suffix = randomBytes(4).toString('hex')
const names = { tenant: `e2e-tenant-${suffix}`, consumer: `e2e-consumer-${suffix}`, key: `e2e-key-${suffix}` }
const team = {
  tenant: `e2e-team-tenant-${suffix}`, provider: `e2e-provider-${suffix}`, consumer: `e2e-user-${suffix}`,
  scope: `zz-e2e-${suffix}:read`, key: `e2e-granted-${suffix}`,
}

async function login(page: Page) {
  await page.goto('/login')
  const box = page.getByRole('textbox', { name: 'JWT' })
  await box.evaluate((element, value) => {
    (element as HTMLTextAreaElement).value = value
    element.dispatchEvent(new Event('input', { bubbles: true }))
  }, token)
  await page.getByRole('button', { name: '登入' }).click()

  // 失敗快照在斷言當下擷取：先等結果、清掉欄位裡的 token，才做斷言。
  const role = page.getByTestId('session-role')
  await role.or(page.getByRole('alert')).first().waitFor({ timeout: 15_000 }).catch(() => {})
  if (await box.isVisible()) await box.fill('')
  await expect(role, '登入失敗').toHaveText('平台管理員')
}

// 建立租戶並把它設為目前操作的租戶。
async function createTenant(page: Page, name: string) {
  const nav = page.getByRole('navigation', { name: '主選單' })
  await nav.getByRole('link', { name: '租戶' }).click()
  await page.getByRole('button', { name: '建立租戶' }).click()
  await page.getByRole('dialog').getByRole('textbox', { name: '名稱' }).fill(name)
  await page.getByRole('dialog').getByRole('button', { name: '建立', exact: true }).click()
  await expect(page.getByRole('dialog')).toBeHidden()

  await nav.getByRole('link', { name: 'Consumer' }).click()
  await page.getByRole('textbox', { name: '以名稱尋找租戶' }).fill(name)
  await page.getByRole('button', { name: '尋找' }).click()
  await page.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name }).click()
}

async function registerConsumer(page: Page, name: string) {
  await page.getByRole('button', { name: '註冊 Consumer' }).click()
  await page.getByRole('dialog').getByRole('textbox', { name: '名稱' }).fill(name)
  await page.getByRole('dialog').getByRole('button', { name: '儲存' }).click()
  await expect(page.getByText(name, { exact: true })).toBeVisible()
}

test('團隊：核可 scope、申請、核准、授權下建立簽章金鑰、收回即撤銷', async ({ page }) => {
  test.setTimeout(150_000)
  await login(page)
  const nav = page.getByRole('navigation', { name: '主選單' })
  const form = page.getByRole('dialog')

  await createTenant(page, team.tenant)
  await registerConsumer(page, team.provider)
  await registerConsumer(page, team.consumer)

  // 兩隊的管理者都是目前使用者；PlatformAdmin 依契約可做每一步（api-spec.md §3.6）。
  await nav.getByRole('link', { name: '團隊' }).click()
  for (const name of [team.provider, team.consumer]) {
    await page.getByRole('button', { name: '註冊團隊' }).click()
    await form.getByRole('textbox', { name: '名稱' }).fill(name)
    await form.getByRole('combobox', { name: 'Consumer' }).click()
    await page.getByRole('option', { name }).click()
    await form.getByRole('button', { name: '加入我自己' }).click()
    await form.getByRole('button', { name: '儲存' }).click()
    await expect(form).toBeHidden()
  }

  await page.getByTestId('team-row').filter({ hasText: team.provider }).getByRole('link', { name: '詳情' }).click()
  await page.getByRole('button', { name: '登錄 scope' }).click()
  await form.getByRole('textbox', { name: 'scope 名稱' }).fill(team.scope)
  await form.getByRole('button', { name: '登錄' }).click()
  await expect(page.getByTestId('team-scopes')).toContainText(team.scope)

  // 團隊註冊的 scope 待核可，核可後才能申請授權與建立金鑰；順帶確認含冒號的名稱經 BFF 編碼後 API 認得。
  await expect(page.getByTestId('team-scopes')).toContainText('待核可')
  await nav.getByRole('link', { name: 'Scope' }).click()
  // 等換頁完成：前一頁對話框的「scope 名稱」也符合下面的定位，太早填會填錯地方，查詢就不帶條件。
  await expect(page.getByRole('heading', { name: 'Scope 管理' })).toBeVisible()
  await page.getByRole('textbox', { name: '名稱' }).fill(team.scope)
  await page.getByRole('button', { name: '查詢' }).click()
  const pending = page.getByTestId('scope-row').filter({ hasText: team.scope })
  await pending.getByRole('button', { name: '核可' }).click()
  await form.getByRole('button', { name: '確認核可' }).click()
  await expect(form).toBeHidden()
  await expect(pending).toHaveCount(0)

  await nav.getByRole('link', { name: '存取授權' }).click()
  await page.getByRole('button', { name: '申請存取' }).click()
  await form.getByRole('combobox', { name: '使用方團隊' }).click()
  await page.getByRole('option', { name: team.consumer }).click()
  await form.getByRole('combobox', { name: '提供方團隊' }).click()
  await page.getByRole('option', { name: team.provider }).click()
  await form.getByRole('checkbox', { name: team.scope }).click()
  await form.getByRole('textbox', { name: '申請理由' }).fill(`e2e 申請 ${suffix}`)
  await form.getByRole('button', { name: '送出申請' }).click()
  await expect(form).toBeHidden()

  await page.getByTestId('grant-row').getByRole('link', { name: '詳情' }).click()
  await page.getByRole('button', { name: '核准', exact: true }).click()
  await form.getByRole('button', { name: '確認核准' }).click()
  await expect(page.getByTestId('grant-status')).toHaveText('生效中')
  const grantId = new URL(page.url()).pathname.split('/').at(-1)!

  await nav.getByRole('link', { name: '金鑰' }).click()
  await page.getByRole('button', { name: '建立金鑰' }).click()
  await form.getByRole('combobox', { name: 'Consumer' }).click()
  await page.getByRole('option', { name: team.consumer }).click()
  await form.getByRole('textbox', { name: '名稱' }).fill(team.key)
  await form.getByRole('combobox', { name: '授權' }).click()
  await page.getByRole('option', { name: new RegExp(team.provider) }).click()
  await form.getByRole('checkbox', { name: team.scope }).click()
  await expect(form.getByRole('radio', { name: 'Bearer 金鑰' })).toBeDisabled()
  await form.getByRole('button', { name: '產生金鑰對' }).click()
  // 私鑰檔只在記憶體事件中，live 模式不讀也不留（preserveOutput: never）。
  const download = page.waitForEvent('download')
  await form.getByRole('button', { name: '下載私鑰' }).click()
  await (await download).delete()
  await form.getByRole('checkbox', { name: '我已妥善保存私鑰檔' }).click()
  await form.getByRole('button', { name: '建立', exact: true }).click()
  const created = page.getByTestId('signature-dialog')
  await expect(created).toContainText('ecdsa-p256-sha256')
  await created.getByRole('button', { name: '關閉' }).click()

  const row = page.getByTestId('key-row').filter({ hasText: team.key })
  await row.getByRole('link', { name: '詳情' }).click()
  await page.getByRole('link', { name: '查看授權' }).click()
  await page.getByRole('button', { name: '收回授權' }).click()
  await form.getByRole('textbox', { name: '原因' }).fill(`e2e 收回 ${suffix}`)
  await form.getByRole('checkbox', { name: '我了解底下的金鑰會立即失效' }).click()
  await form.getByRole('button', { name: '確認收回' }).click()
  await expect(page.getByTestId('grant-status')).toHaveText('已收回')

  await nav.getByRole('link', { name: '金鑰' }).click()
  await expect(row).toContainText('已撤銷')

  await nav.getByRole('link', { name: '稽核' }).click()
  await page.getByRole('textbox', { name: '資源 ID' }).fill(grantId)
  await expect(async () => {
    await page.getByRole('button', { name: '查詢' }).first().click()
    await expect(page.getByText(`原因：e2e 收回 ${suffix}`)).toBeVisible({ timeout: 2_000 })
  }).toPass({ timeout: 60_000 })
  await expect(page.getByText('收回存取授權').first()).toBeVisible()

  // scope 登錄不能刪除：停用它，才不會留在大家的可選清單裡。
  await nav.getByRole('link', { name: 'Scope' }).click()
  await expect(page.getByRole('heading', { name: 'Scope 管理' })).toBeVisible()
  await page.getByRole('textbox', { name: '名稱' }).fill(team.scope)
  await page.getByRole('combobox', { name: '清單' }).click()
  await page.getByRole('option', { name: '已指派' }).click()
  const owned = page.getByTestId('scope-row').filter({ hasText: team.scope })
  await owned.getByRole('button', { name: '收回' }).click()
  await form.getByRole('button', { name: '確認收回' }).click()
  await expect(form).toBeHidden()
  await expect(owned).toHaveCount(0)
})

// 放最後：登出會作廢 E2E_ADMIN_TOKEN，之後不能再用它登入。
test('登入到撤銷、稽核、登出', async ({ page }) => {
  test.setTimeout(120_000)

  await login(page)

  const nav = page.getByRole('navigation', { name: '主選單' })
  await createTenant(page, names.tenant)
  await registerConsumer(page, names.consumer)

  await nav.getByRole('link', { name: '金鑰' }).click()
  await page.getByRole('button', { name: '建立金鑰' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('combobox', { name: 'Consumer' }).click()
  await page.getByRole('option', { name: names.consumer }).click()
  await form.getByRole('textbox', { name: '名稱' }).fill(names.key)
  // 指名無主的 scope：清單裡可能有先前團隊流程留下、需要授權的 scope。
  await form.getByRole('checkbox', { name: 'orders:read' }).click()
  await form.getByRole('radio', { name: 'Bearer 金鑰' }).click()
  await form.getByRole('button', { name: '建立', exact: true }).click()

  const secret = page.getByTestId('secret-dialog')
  await expect(secret).toBeVisible()
  const rawKey = (await secret.getByTestId('raw-key').textContent())?.trim() ?? ''
  expect(rawKey.length > 20, '沒有顯示完整金鑰').toBe(true)
  await secret.getByRole('button', { name: '我已保存，關閉' }).click()
  await expect(secret).toBeHidden()
  expect((await page.content()).includes(rawKey), '關閉後頁面仍含完整金鑰').toBe(false)

  await page.getByTestId('key-row').filter({ hasText: names.key }).getByRole('link', { name: '詳情' }).click()
  await expect(page.getByRole('heading', { name: new RegExp(names.key) })).toBeVisible()
  const keyId = new URL(page.url()).pathname.split('/').at(-1)!

  await page.getByRole('button', { name: '撤銷' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('textbox', { name: '原因' }).fill(`e2e 撤銷 ${suffix}`)
  await dialog.getByRole('checkbox', { name: '我了解撤銷無法復原' }).click()
  await dialog.getByRole('button', { name: '確認撤銷' }).click()
  await expect(dialog).toBeHidden()
  await expect(page.getByRole('heading', { name: new RegExp(names.key) })).toContainText('已撤銷')

  // 稽核紀錄經 outbox 與 RabbitMQ 非同步寫入，重查到出現為止。
  await nav.getByRole('link', { name: '稽核' }).click()
  await page.getByRole('textbox', { name: '資源 ID' }).fill(keyId)
  await expect(async () => {
    await page.getByRole('button', { name: '查詢' }).first().click()
    await expect(page.getByText(`原因：e2e 撤銷 ${suffix}`)).toBeVisible({ timeout: 2_000 })
  }).toPass({ timeout: 60_000 })
  await expect(page.getByText('撤銷金鑰').first()).toBeVisible()

  const copied = await page.context().cookies()
  await page.getByRole('button', { name: '登出' }).click()
  await expect(page).toHaveURL(/\/login/)
  expect((await page.request.get('/api/bff/scopes')).status()).toBe(401)
  // 登出前複製走的 cookie 也不能再用。
  await page.context().addCookies(copied)
  expect((await page.request.get('/api/bff/scopes')).status()).toBe(401)
})
