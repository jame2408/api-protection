import { createPublicKey, generateKeyPairSync } from 'node:crypto'
import { describe, expect, it } from 'vitest'
import { checkPublicKey, generateSigningKey, looksLikePrivateKey, parsePublicKey } from '../shared/utils/signing-key'

const p256 = generateKeyPairSync('ec', { namedCurve: 'P-256' })
const publicPem = p256.publicKey.export({ type: 'spki', format: 'pem' }).toString()
const privatePem = p256.privateKey.export({ type: 'pkcs8', format: 'pem' }).toString()
const body = (pem: string) => pem.replace(/-----[^-]+-----|\s/g, '')

describe('產生簽章金鑰', () => {
  it('公鑰是 P-256 SPKI，私鑰是與它成對的 PKCS#8', async () => {
    const pair = await generateSigningKey()

    expect(pair.publicKey).toMatch(/^-----BEGIN PUBLIC KEY-----\n/)
    expect(pair.privateKey).toMatch(/^-----BEGIN PRIVATE KEY-----\n/)
    expect(createPublicKey(pair.publicKey).asymmetricKeyDetails?.namedCurve).toBe('prime256v1')
    expect(createPublicKey(pair.privateKey).export({ type: 'spki', format: 'pem' })).toBe(pair.publicKey)
    expect(pair.publicKey).not.toContain(body(pair.privateKey))
  })
})

describe('私鑰偵測', () => {
  it.each([
    privatePem,
    p256.privateKey.export({ type: 'sec1', format: 'pem' }).toString(),
    body(privatePem),
    `${publicPem}${privatePem}`,
    '-----BEGIN OPENSSH PRIVATE KEY-----\nfake\n-----END OPENSSH PRIVATE KEY-----',
    '-----BEGIN ENCRYPTED PRIVATE KEY-----\nfake',
    'PuTTY-User-Key-File-3: ecdsa-sha2-nistp256',
    JSON.stringify(p256.privateKey.export({ format: 'jwk' })),
  ])('認得 %#', (text) => {
    expect(looksLikePrivateKey(text)).toBe(true)
    expect(parsePublicKey(text)).toBeNull()
  })

  it('公鑰不算', () => {
    expect(looksLikePrivateKey(publicPem)).toBe(false)
  })
})

describe('公鑰檢查', () => {
  it('拒絕壓縮點：同一把公鑰只有一種編碼', () => {
    const jwk = p256.publicKey.export({ format: 'jwk' })
    const x = Buffer.from(jwk.x!, 'base64url')
    const sign = Buffer.from([Buffer.from(jwk.y!, 'base64url').at(-1)! % 2 === 0 ? 2 : 3])
    const der = Buffer.concat([Buffer.from('3039301306072a8648ce3d020106082a8648ce3d030107032200', 'hex'), sign, x])
    const compressed = `-----BEGIN PUBLIC KEY-----\n${der.toString('base64')}\n-----END PUBLIC KEY-----`

    // 先確認這是合法的同一把公鑰，否則測到的只是格式錯誤。
    expect(createPublicKey(compressed).export({ format: 'jwk' })).toEqual(jwk)
    expect(parsePublicKey(compressed)).toBeNull()
  })

  it('接受 P-256 SPKI PEM，重新排版後送出', () => {
    expect(parsePublicKey(`\r\n  ${publicPem.replaceAll('\n', '\r\n')}  `)).toBe(publicPem)
    expect(checkPublicKey(publicPem)).toBeNull()
  })

  it.each([
    '',
    body(publicPem),
    `註解\n${publicPem}`,
    publicPem.replaceAll('PUBLIC KEY', 'CERTIFICATE'),
    // 把私鑰內容套上公鑰標頭，不能因此被送出。
    privatePem.replaceAll('PRIVATE KEY', 'PUBLIC KEY'),
    '-----BEGIN PUBLIC KEY-----\n!!!!\n-----END PUBLIC KEY-----',
    generateKeyPairSync('ec', { namedCurve: 'P-384' }).publicKey.export({ type: 'spki', format: 'pem' }).toString(),
    generateKeyPairSync('ed25519').publicKey.export({ type: 'spki', format: 'pem' }).toString(),
  ])('拒絕 %#', (text) => {
    expect(parsePublicKey(text)).toBeNull()
    expect(checkPublicKey(text)).not.toBeNull()
  })
})
