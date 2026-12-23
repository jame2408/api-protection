import { expect, type Page } from '@playwright/test'
import { fakeToken } from '../test/fake-token'

export const tenantId = '11111111-1111-4111-8111-111111111111'

export async function login(page: Page, claims: Record<string, unknown> = {}) {
  const token = fakeToken({ tenantId, name: '王小明', ...claims })
  await page.goto('/login')
  await page.getByRole('textbox', { name: 'JWT' }).fill(token)
  await page.getByRole('button', { name: '登入' }).click()
  await expect(page.getByTestId('session-role')).toBeVisible()
  return token
}
