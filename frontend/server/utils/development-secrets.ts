import { createHash } from 'node:crypto'

// docker-compose.yml 與 README 內公開的值；只比對雜湊，不在程式碼放明文。
const PUBLISHED = {
  NUXT_SESSION_PASSWORD: [
    '0eaf82c27410d9fcdd1d82beb0571e08a3e7974a501650c8d9c97d1583d0afbe',
    '3780cbd170c1eaacfbff05b365dcb64c8e83d62210a20a111a13bc741adc23db',
  ],
  NUXT_OIDC_CLIENT_SECRET: ['772e46439392ea039dcd13a47b346270360a7b400dfe6661ee2d3aa84c4f0d18'],
}

export function developmentSecretCheck(config: {
  sessionPassword: string
  allowDevelopmentSecrets: unknown
  oidc?: { clientSecret: unknown }
}) {
  const values = { NUXT_SESSION_PASSWORD: config.sessionPassword, NUXT_OIDC_CLIENT_SECRET: String(config.oidc?.clientSecret ?? '') }
  const names = (Object.keys(PUBLISHED) as (keyof typeof PUBLISHED)[])
    .filter(name => PUBLISHED[name].includes(createHash('sha256').update(values[name]).digest('hex')))
  const messages = names.map(name => `${name} 是公開的開發用值，任何人都知道，請換成自己的`)

  return String(config.allowDevelopmentSecrets) === 'true'
    ? { problems: [] as string[], warnings: messages }
    : { problems: messages, warnings: [] as string[] }
}
