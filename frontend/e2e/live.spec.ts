// 對真後端跑的冒煙流程（npm run test:e2e:live）。會建立真的資料。
// 失敗訊息不得帶出 token 或金鑰：token 不經 fill()（會進 call log），比對只用布林值。
import { randomBytes } from 'node:crypto'
import { expect, test } from '@playwright/test'

const token = process.env.E2E_ADMIN_TOKEN ?? ''
const suffix = randomBytes(4).toString('hex')
const names = { tenant: `e2e-tenant-${suffix}`, consumer: `e2e-consumer-${suffix}`, key: `e2e-key-${suffix}` }

test('登入到撤銷、稽核、登出', async ({ page }) => {
  test.setTimeout(120_000)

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

  const nav = page.getByRole('navigation', { name: '主選單' })
  await nav.getByRole('link', { name: '租戶' }).click()
  await page.getByRole('button', { name: '建立租戶' }).click()
  await page.getByRole('dialog').getByRole('textbox', { name: '名稱' }).fill(names.tenant)
  await page.getByRole('dialog').getByRole('button', { name: '建立', exact: true }).click()
  await expect(page.getByRole('dialog')).toBeHidden()

  await nav.getByRole('link', { name: 'Consumer' }).click()
  await page.getByRole('textbox', { name: '以名稱尋找租戶' }).fill(names.tenant)
  await page.getByRole('button', { name: '尋找' }).click()
  await page.getByRole('combobox', { name: '租戶' }).click()
  await page.getByRole('option', { name: names.tenant }).click()
  await page.getByRole('button', { name: '註冊 Consumer' }).click()
  await page.getByRole('dialog').getByRole('textbox', { name: '名稱' }).fill(names.consumer)
  await page.getByRole('dialog').getByRole('button', { name: '儲存' }).click()
  await expect(page.getByText(names.consumer, { exact: true })).toBeVisible()

  await nav.getByRole('link', { name: '金鑰' }).click()
  await page.getByRole('button', { name: '建立金鑰' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('combobox', { name: 'Consumer' }).click()
  await page.getByRole('option', { name: names.consumer }).click()
  await form.getByRole('textbox', { name: '名稱' }).fill(names.key)
  await form.getByRole('checkbox').first().click()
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

  await page.getByRole('button', { name: '登出' }).click()
  await expect(page).toHaveURL(/\/login/)
  expect((await page.request.get('/api/bff/scopes')).status()).toBe(401)
})
