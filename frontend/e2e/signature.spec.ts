// 請求簽章（ADR-037）的介面流程。首要斷言：私鑰絕不離開瀏覽器。
import { createPrivateKey, createPublicKey, generateKeyPairSync } from 'node:crypto'
import { readFile } from 'node:fs/promises'
import { expect, test, type BrowserContext, type Page } from '@playwright/test'
import { login, tenantId } from './login'

const tenantAdmin = {}
const platform = { role: 'PlatformAdmin', tenantId: undefined }

function nodePair() {
  const pair = generateKeyPairSync('ec', { namedCurve: 'P-256' })
  return {
    publicKey: pair.publicKey.export({ type: 'spki', format: 'pem' }).toString(),
    privateKey: pair.privateKey.export({ type: 'pkcs8', format: 'pem' }).toString(),
  }
}

/** 私鑰可能外流的形狀：PEM 各行（前兩行含私密純量）與 JWK 的 d。 */
function secretsOf(privatePem: string) {
  const lines = privatePem.split('\n').filter(l => l && !l.startsWith('-----'))
  const { d } = createPrivateKey(privatePem).export({ format: 'jwk' }) as { d: string }
  return ['PRIVATE KEY', lines[0]!, lines[1]!, d]
}

/** 記下瀏覽器發出的每個請求（網址、標頭、本文）。 */
function recordRequests(context: BrowserContext) {
  const sent: string[] = []
  context.on('request', (request) => {
    sent.push([request.url(), JSON.stringify(request.headers()), request.postDataBuffer()?.toString('utf8') ?? ''].join('\n'))
  })
  return sent
}

async function expectAbsent(page: Page, sent: string[], secrets: string[]) {
  const kept = await page.evaluate(() => [
    document.documentElement.outerHTML, JSON.stringify(localStorage), JSON.stringify(sessionStorage),
    document.cookie, location.href,
    ...[...document.querySelectorAll('input, textarea')].map(e => (e as HTMLInputElement).value),
  ].join('\n'))
  for (const secret of secrets) {
    expect(sent.filter(r => r.includes(secret)), '私鑰出現在請求中').toEqual([])
    expect(kept.includes(secret), '私鑰留在頁面或儲存').toBe(false)
  }
}

async function openCreate(page: Page, name: string, scope: string) {
  await page.getByRole('link', { name: '金鑰', exact: true }).click()
  await page.getByRole('button', { name: '建立金鑰' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('combobox', { name: 'Consumer' }).click()
  await page.getByRole('option', { name: 'Report Service' }).click()
  await form.getByRole('textbox', { name: '名稱' }).fill(name)
  await form.getByRole('checkbox', { name: scope }).click()
  return form
}

async function downloadPrivateKey(page: Page) {
  const form = page.getByRole('dialog')
  await form.getByRole('button', { name: /^(產生金鑰對|重新產生)$/ }).click()
  const waiting = page.waitForEvent('download')
  await form.getByRole('button', { name: '下載私鑰' }).click()
  const download = await waiting
  expect(download.suggestedFilename()).toMatch(/\.pem$/)
  const pem = await readFile(await download.path(), 'utf8')
  expect(pem).toMatch(/^-----BEGIN PRIVATE KEY-----\n/)
  await expect(form.getByRole('button', { name: '下載私鑰' })).toHaveCount(0)
  await expect(form).toContainText('私鑰已下載')
  return pem
}

async function redownload(page: Page) {
  const waiting = page.waitForEvent('download')
  await page.getByRole('dialog').getByRole('button', { name: '重新下載' }).click()
  return readFile(await (await waiting).path(), 'utf8')
}

const confirmSaved = (page: Page) => page.getByRole('dialog').getByRole('checkbox', { name: '我已妥善保存私鑰檔' }).click()

/** 記下 blob URL 的建立與釋放：私鑰檔的 URL 不能一直掛著。 */
async function recordBlobUrls(page: Page) {
  await page.addInitScript(() => {
    const urls = { created: [] as string[], revoked: [] as string[] }
    const create = URL.createObjectURL.bind(URL)
    const revoke = URL.revokeObjectURL.bind(URL)
    URL.createObjectURL = (blob) => {
      const url = create(blob)
      urls.created.push(url)
      return url
    }
    URL.revokeObjectURL = (url) => {
      urls.revoked.push(url)
      revoke(url)
    }
    Object.assign(window, { blobUrls: urls })
  })
  return () => page.evaluate(() => (window as unknown as { blobUrls: { created: string[], revoked: string[] } }).blobUrls)
}

const row = (page: Page, name: string) => page.getByTestId('key-row').filter({ hasText: name })

test('瀏覽器產生金鑰對建立簽章金鑰，私鑰不出現在任何請求', async ({ page, context }) => {
  const sent = recordRequests(context)
  await login(page, tenantAdmin)
  const form = await openCreate(page, 'signed-generated', 'pii:read')

  await expect(form.getByRole('radio', { name: 'Bearer 金鑰' })).toBeDisabled()
  await expect(form.getByRole('radio', { name: '簽章金鑰' })).toBeChecked()
  await expect(form).toContainText('pii:read 需要簽章')

  // 產生了但還沒下載，不能建立：否則拿不到私鑰。
  await form.getByRole('button', { name: '產生金鑰對' }).click()
  await form.getByRole('button', { name: '建立', exact: true }).click()
  await expect(form.getByRole('alert')).toContainText('下載私鑰')

  const privatePem = await downloadPrivateKey(page)
  // 下載不代表存妥：沒勾選不能送出。
  await form.getByRole('button', { name: '建立', exact: true }).click()
  await expect(form.getByRole('alert')).toContainText('妥善保存')
  expect(sent.filter(r => r.includes('signed-generated'))).toEqual([])
  // 送出前可重新下載同一把；私鑰仍不進頁面、儲存或請求。
  expect(await redownload(page)).toBe(privatePem)
  await expectAbsent(page, sent, secretsOf(privatePem))
  await confirmSaved(page)
  const posted = page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/keys'))
  await form.getByRole('button', { name: '建立', exact: true }).click()
  const body = (await posted).postDataJSON()

  // 送出的正是下載那把私鑰的公鑰。
  expect(body.credentialType).toBe('Signature')
  expect(body.publicKey).toBe(createPublicKey(privatePem).export({ type: 'spki', format: 'pem' }))

  const created = page.getByTestId('signature-dialog')
  await expect(created).toContainText('ecdsa-p256-sha256')
  await expect(created.getByTestId('key-id')).toHaveText(/^[0-9a-f-]{36,}$/)
  await expect(created.getByTestId('thumbprint')).not.toBeEmpty()
  await expect(page.getByTestId('secret-dialog')).toHaveCount(0)
  await created.getByRole('button', { name: '關閉' }).click()
  await expect(created).toBeHidden()

  await expect(row(page, 'signed-generated')).toContainText('簽章金鑰')
  expect(sent.some(r => r.includes('BEGIN PUBLIC KEY')), '沒有攔到建立請求').toBe(true)
  await expectAbsent(page, sent, secretsOf(privatePem))

  // 送出成功即清除：重開表單拿不回上一把。
  await page.getByRole('button', { name: '建立金鑰' }).click()
  await expect(form.getByRole('button', { name: '產生金鑰對' })).toBeVisible()
  await expect(form.getByRole('button', { name: '重新下載' })).toHaveCount(0)
})

test('私鑰檔 URL 延遲釋放；重新產生、關閉即清除', async ({ page, context }) => {
  const sent = recordRequests(context)
  const blobUrls = await recordBlobUrls(page)
  await page.clock.install()
  await login(page, tenantAdmin)
  const form = await openCreate(page, 'signed-discarded', 'pii:read')

  const first = await downloadPrivateKey(page)
  // 立刻釋放會讓較慢的瀏覽器下載失敗。
  await page.clock.runFor(50_000)
  expect((await blobUrls()).revoked).toEqual([])
  await page.clock.runFor(11_000)
  expect((await blobUrls()).revoked).toEqual((await blobUrls()).created)

  await confirmSaved(page)
  await form.getByRole('button', { name: '重新產生' }).click()
  await expect(form.getByRole('button', { name: '重新下載' })).toHaveCount(0)
  await expect(form.getByRole('checkbox', { name: '我已妥善保存私鑰檔' })).toHaveCount(0)
  await form.getByRole('button', { name: '建立', exact: true }).click()
  await expect(form.getByRole('alert')).toContainText('下載私鑰')

  const second = await downloadPrivateKey(page)
  expect(second).not.toBe(first)
  await form.getByRole('button', { name: '取消' }).click()
  await expect(form).toBeHidden()
  // 關閉時不等計時器。
  await expect.poll(async () => (await blobUrls()).revoked.length).toBe((await blobUrls()).created.length)

  await page.getByRole('button', { name: '建立金鑰' }).click()
  await expect(form.getByRole('button', { name: '重新下載' })).toHaveCount(0)
  await expectAbsent(page, sent, [...secretsOf(first), ...secretsOf(second)])
})

test('貼上私鑰就地擋下；公鑰可建立、詳情、篩選與輪替', async ({ page, context }) => {
  const sent = recordRequests(context)
  const pasted = nodePair()
  await login(page, tenantAdmin)
  const form = await openCreate(page, 'signed-pasted', 'pii:read')
  await form.getByRole('radio', { name: '貼上公鑰' }).click()
  const box = form.getByRole('textbox', { name: '公鑰 PEM' })

  // 連貼兩次：欄位每次都要清掉。
  for (let attempt = 0; attempt < 2; attempt++) {
    await box.fill(pasted.privateKey)
    await expect(box).toHaveValue('')
    await expect(form.getByTestId('private-key-blocked')).toContainText('私鑰')
  }
  await form.getByRole('button', { name: '建立', exact: true }).click()
  await expect(form.getByRole('alert').filter({ hasText: '請產生金鑰對' })).toBeVisible()
  expect(sent.filter(r => r.startsWith('http') && r.includes('signed-pasted'))).toEqual([])

  await box.fill(pasted.publicKey)
  await expect(form.getByTestId('private-key-blocked')).toHaveCount(0)
  await form.getByRole('button', { name: '建立', exact: true }).click()
  await page.getByTestId('signature-dialog').getByRole('button', { name: '關閉' }).click()

  await row(page, 'signed-pasted').getByRole('link', { name: '詳情' }).click()
  const main = page.getByRole('main')
  await expect(main).toContainText('ecdsa-p256-sha256')
  await expect(main).toContainText('公鑰指紋')
  await expect(main.getByRole('link', { name: /簽章範例/ })).toHaveAttribute('href', /samples\/request-signing/)

  // 輪替：同一把公鑰被拒，換新的才行。
  await page.getByRole('button', { name: '輪替' }).click()
  const rotate = page.getByRole('dialog')
  await rotate.getByRole('radio', { name: '貼上公鑰' }).click()
  await rotate.getByRole('textbox', { name: '公鑰 PEM' }).fill(pasted.publicKey)
  await rotate.getByRole('button', { name: '確認輪替' }).click()
  await expect(rotate.getByRole('alert')).toContainText('這把公鑰已經登記過')
  await rotate.getByRole('radio', { name: '在瀏覽器產生' }).click()
  const rotatedPem = await downloadPrivateKey(page)
  await rotate.getByRole('button', { name: '確認輪替' }).click()
  await expect(rotate.getByRole('alert')).toContainText('妥善保存')
  await confirmSaved(page)
  await rotate.getByRole('button', { name: '確認輪替' }).click()
  await page.getByTestId('signature-dialog').getByRole('button', { name: '關閉' }).click()

  await page.getByRole('link', { name: '回金鑰列表' }).click()
  await page.getByRole('combobox', { name: '憑證類型' }).click()
  await page.getByRole('option', { name: '簽章金鑰' }).click()
  await page.getByRole('button', { name: '查詢' }).click()
  await expect(row(page, 'legacy-billing')).toHaveCount(0)
  await expect(row(page, 'signed-pasted')).toHaveCount(2)

  await expectAbsent(page, sent, [...secretsOf(pasted.privateKey), ...secretsOf(rotatedPem)])
})

test('非安全情境只能貼上公鑰', async ({ page }) => {
  await page.addInitScript(() => Object.defineProperty(window, 'isSecureContext', { value: false }))
  await login(page, tenantAdmin)
  const form = await openCreate(page, 'signed-insecure', 'pii:read')

  await expect(form).toContainText('https 或 localhost')
  await expect(form.getByRole('button', { name: '產生金鑰對' })).toHaveCount(0)
  await expect(form.getByRole('textbox', { name: '公鑰 PEM' })).toBeVisible()
})

test('Scope：核可時預設需要簽章；開啟要求時受影響金鑰需二次確認', async ({ page, baseURL }) => {
  await login(page, platform)
  const teams = await (await page.request.get(`/api/bff/tenants/${tenantId}/teams`)).json()
  const payments = teams.data.find((t: { name: string }) => t.name === 'payments')
  const registered = await page.request.post(`/api/bff/tenants/${tenantId}/teams/${payments.teamId}/scopes`,
    { headers: { origin: baseURL! }, data: { name: 'pii:export' } })
  expect(registered.ok()).toBe(true)

  await page.getByRole('link', { name: 'Scope', exact: true }).click()
  const scopeRow = (name: string) => page.getByTestId('scope-row').filter({ hasText: name })
  const form = page.getByRole('dialog')
  await scopeRow('pii:export').getByRole('button', { name: '核可' }).click()
  await expect(form.getByRole('checkbox', { name: '需要簽章' })).toBeChecked()
  const approval = page.waitForRequest(r => r.url().endsWith('/approve'))
  await form.getByRole('button', { name: '確認核可' }).click()
  expect((await approval).postDataJSON()).toEqual({ requiresSignature: true })
  await expect(form).toBeHidden()

  await page.getByRole('combobox', { name: '清單' }).click()
  await page.getByRole('option', { name: '無主' }).click()
  await expect(scopeRow('billing:read')).toContainText('不需簽章')
  await scopeRow('billing:read').getByRole('button', { name: '要求簽章' }).click()
  // 後果要在按下確認前就講清楚：不只這個 scope，且 Gateway 快取可能延後。
  await expect(form).toContainText('所有請求都會被拒，不只這個 scope')
  await expect(form).toContainText('收到失效事件或快取到期')
  await form.getByRole('button', { name: '確認開啟' }).click()
  const warning = form.getByTestId('scope-in-use')
  await expect(warning).toContainText('1 把 Bearer 金鑰')
  await expect(warning).toContainText('1 個租戶')
  const force = form.getByRole('button', { name: '仍要執行' })
  await expect(force).toBeDisabled()
  await form.getByRole('checkbox', { name: /所有請求都會被拒，不只這個 scope/ }).click()
  await force.click()
  await expect(form).toBeHidden()
  await expect(scopeRow('billing:read')).toContainText('需要簽章')

  await scopeRow('billing:read').getByRole('button', { name: '取消簽章要求' }).click()
  await form.getByRole('button', { name: '確認取消' }).click()
  await expect(form).toBeHidden()
  await expect(scopeRow('billing:read')).toContainText('不需簽章')
})
