// 對 `docker compose --profile oidc` 的真 Keycloak 跑（npm run test:e2e:oidc）。會建立真的資料。
// 帳密是 docker/keycloak 匯入檔內的公開假值；token 與金鑰不得出現在輸出。
import { randomBytes } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'

const app = process.env.E2E_BASE_URL ?? 'http://localhost:3000'
const api = process.env.E2E_API_URL ?? 'http://localhost:8080'
const idp = process.env.E2E_IDP_URL ?? 'http://idp.localhost:18081'
const password = 'dev-only-password'
const suffix = randomBytes(4).toString('hex')

async function signIn(page: Page, username: string) {
  await page.getByRole('button', { name: '以公司帳號登入' }).or(page.getByRole('link', { name: '以公司帳號登入' })).click()
  await expect(page).toHaveURL(new RegExp(`^${idp}/realms/apikeymgmt/`))
  await page.locator('#username').fill(username)
  await page.locator('#password').fill(password)
  await page.locator('#kc-login').click()
}

test('以 Keycloak 登入、寫入、登出後 IdP 工作階段也結束', async ({ page }) => {
  await page.goto('/tenants')
  await expect(page).toHaveURL(/\/login\?returnTo=/)
  await expect(page.getByRole('textbox', { name: 'JWT' })).toHaveCount(0)

  await signIn(page, 'platform-admin')

  await expect(page).toHaveURL(`${app}/tenants`)
  await expect(page.getByTestId('session-role')).toHaveText('平台管理員')
  const visible = await page.evaluate(() => [
    document.documentElement.outerHTML, JSON.stringify(localStorage), JSON.stringify(sessionStorage),
    document.cookie, location.href,
  ].join('\n'))
  expect(/eyJ[\w-]{10,}\./.test(visible), '頁面讀得到 JWT').toBe(false)

  await page.getByRole('navigation', { name: '主選單' }).getByRole('link', { name: '總覽' }).click()
  await expect(page).toHaveURL(`${app}/`)
  await page.getByRole('navigation', { name: '主選單' }).getByRole('link', { name: '租戶' }).click()
  await page.getByRole('button', { name: '建立租戶' }).click()
  await page.getByRole('dialog').getByRole('textbox', { name: '名稱' }).fill(`oidc-tenant-${suffix}`)
  await page.getByRole('dialog').getByRole('button', { name: '建立', exact: true }).click()
  await expect(page.getByRole('dialog')).toBeHidden()
  await expect(page.getByText(`oidc-tenant-${suffix}`).first()).toBeVisible()

  await page.getByRole('button', { name: '登出' }).click()
  await expect(page).toHaveURL(`${app}/login`)
  expect((await page.request.get('/api/bff/scopes')).status()).toBe(401)

  // IdP 工作階段若還在，這一步會直接回到應用程式而看不到帳密表單。
  await signIn(page, 'tenant-admin')
  await expect(page.getByTestId('session-role')).toHaveText('租戶管理員')
})

for (const [username, role] of [['security-admin', '安全管理員'], ['consumer', 'API 消費者']] as const) {
  test(`${username} 可以登入`, async ({ page }) => {
    await page.goto('/login')
    await signIn(page, username)
    await expect(page.getByTestId('session-role')).toHaveText(role)
  })
}

test('client credentials 的 KeyValidator token 可呼叫 validate-key，但不能當人用', async ({ request }) => {
  const token = await request.post(`${idp.replace('idp.localhost', '127.0.0.1')}/realms/apikeymgmt/protocol/openid-connect/token`, {
    // KC_HOSTNAME 固定了 issuer：改打 127.0.0.1（Node 不一定解析得了 *.localhost）簽出的 iss 仍是 idp.localhost。
    form: {
      grant_type: 'client_credentials',
      client_id: 'apikeymgmt-gateway',
      client_secret: 'dev-only-gateway-client-secret',
    },
  })
  expect(token.status()).toBe(200)
  const { access_token } = await token.json() as { access_token: string }

  const response = await request.post(`${api}/api/internal/v1/validate-key`, {
    headers: { authorization: `Bearer ${access_token}` },
    data: { apiKey: 'NOTAREALKEY', sourceIp: '203.0.113.1', requestedScope: 'orders:read', environment: 'Production' },
  })
  expect(response.status()).toBe(200)
  expect(await response.json()).toMatchObject({ valid: false, errorCode: 'KEY_FORMAT_INVALID' })

  // 服務的 token 不能當人用。
  const scopes = await request.get(`${api}/api/v1/scopes`, { headers: { authorization: `Bearer ${access_token}` } })
  expect(scopes.status()).toBe(403)
})
