import { createHash } from 'node:crypto'

// docker-compose.yml 內公開的值；只比對雜湊，不在程式碼放明文。
const PUBLISHED_SESSION_PASSWORD_SHA256 = '0eaf82c27410d9fcdd1d82beb0571e08a3e7974a501650c8d9c97d1583d0afbe'

export function developmentSecretCheck(config: { sessionPassword: string, allowDevelopmentSecrets: unknown }) {
  const problems: string[] = []
  const warnings: string[] = []
  if (createHash('sha256').update(config.sessionPassword).digest('hex') === PUBLISHED_SESSION_PASSWORD_SHA256) {
    if (String(config.allowDevelopmentSecrets) === 'true') warnings.push('NUXT_SESSION_PASSWORD 是公開的開發用值，任何人都能偽造工作階段')
    else problems.push('NUXT_SESSION_PASSWORD 是公開的開發用值，請換成自己的')
  }
  return { problems, warnings }
}
