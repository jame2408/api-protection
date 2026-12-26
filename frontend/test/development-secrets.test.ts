import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'
import { developmentSecretCheck } from '../server/utils/development-secrets'

const compose = readFileSync(new URL('../../docker-compose.yml', import.meta.url), 'utf8')
// 直接讀 compose：改了公開值而沒更新雜湊，這裡會紅。
const published = compose.match(/NUXT_SESSION_PASSWORD: "([^"]+)"/)![1]!

describe('公開的開發用機密', () => {
  it('預設拒絕 compose 內的 session 密碼，訊息不含它的值', () => {
    const result = developmentSecretCheck({ sessionPassword: published, allowDevelopmentSecrets: '' })

    expect(result.problems).toEqual([expect.stringContaining('NUXT_SESSION_PASSWORD')])
    expect(JSON.stringify(result)).not.toContain(published)
  })

  // 照抄 README 的指令就會用到的值，跟 compose 的一樣是公開的。
  it('也拒絕 README 範例的 session 密碼', () => {
    const readme = readFileSync(new URL('../../README.md', import.meta.url), 'utf8')
    const examples = [...readme.matchAll(/NUXT_SESSION_PASSWORD=(\S+)/g)].map(match => match[1]!)

    expect(examples.length).toBeGreaterThan(0)
    for (const sessionPassword of examples) {
      expect(developmentSecretCheck({ sessionPassword, allowDevelopmentSecrets: '' }).problems)
        .toEqual([expect.stringContaining('NUXT_SESSION_PASSWORD')])
    }
  })

  it.each([true, 'true'])('明示放行 %j 時只警告', (allow) => {
    const result = developmentSecretCheck({ sessionPassword: published, allowDevelopmentSecrets: allow })

    expect(result.problems).toEqual([])
    expect(result.warnings).toEqual([expect.stringContaining('NUXT_SESSION_PASSWORD')])
  })

  it('自己的密碼沒有問題', () => {
    expect(developmentSecretCheck({ sessionPassword: 'fake-unpublished-password-000000000000', allowDevelopmentSecrets: '' }))
      .toEqual({ problems: [], warnings: [] })
  })

  it('拒絕公開的 OIDC client secret', () => {
    const secret = compose.match(/NUXT_OIDC_CLIENT_SECRET: "([^"]+)"/)![1]!
    const result = developmentSecretCheck({
      sessionPassword: 'fake-unpublished-password-000000000000', allowDevelopmentSecrets: '', oidc: { clientSecret: secret },
    })

    expect(result.problems).toEqual([expect.stringContaining('NUXT_OIDC_CLIENT_SECRET')])
    expect(JSON.stringify(result)).not.toContain(secret)
  })

  it('compose 的 web 明示放行', () => {
    expect(compose).toContain('NUXT_ALLOW_DEVELOPMENT_SECRETS: "true"')
  })
})
