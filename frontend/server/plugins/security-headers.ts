import { randomBytes } from 'node:crypto'
import { setResponseHeader } from 'h3'

// Nuxt 的啟動指令稿是 inline，以每次回應不同的 nonce 放行。
export default defineNitroPlugin((nitro) => {
  if (import.meta.dev) return

  nitro.hooks.hook('render:html', (html, { event }) => {
    const nonce = randomBytes(16).toString('base64')
    for (const part of ['head', 'bodyPrepend', 'body', 'bodyAppend'] as const) {
      html[part] = html[part].map(chunk => chunk.replace(/<script\b/g, `<script nonce="${nonce}"`))
    }
    setResponseHeader(event, 'Content-Security-Policy', [
      'default-src \'self\'',
      `script-src 'self' 'nonce-${nonce}'`,
      'style-src \'self\' \'unsafe-inline\'',
      'img-src \'self\' data:',
      'font-src \'self\'',
      'connect-src \'self\'',
      'object-src \'none\'',
      'base-uri \'none\'',
      'form-action \'self\'',
      'frame-ancestors \'none\'',
    ].join('; '))
    setResponseHeader(event, 'Cache-Control', 'no-store')
  })
})
