// 簽章金鑰（ADR-037）。只有公鑰可以離開瀏覽器：送出的一律是這裡驗過、重新排版的 SPKI。

const ALGORITHM = { name: 'ECDSA', namedCurve: 'P-384' } as const

// P-384 SubjectPublicKeyInfo 的固定開頭（未壓縮點）與總長。API 只收這一種編碼。
const SPKI_PREFIX = '3076301006072a8648ce3d020106052b8104002203620004'
const SPKI_LENGTH = 120

// PEM／PuTTY／JWK，以及去掉標頭的 PKCS#8、SEC1 私鑰（P-384，以及已停用但仍可能貼錯的 P-256）。
const PRIVATE_KEY = /PRIVATE KEY|PuTTY-User-Key-File|"d"\s*:|MIG2AgEAMBAGByqGSM49|MIGkAgEBBD|MIGHAgEAMBMGByqGSM49|MHcCAQEEI/i

const PUBLIC_PEM = /^-----BEGIN PUBLIC KEY-----([A-Za-z0-9+/=\s]+)-----END PUBLIC KEY-----$/

export function looksLikePrivateKey(text: string): boolean {
  return PRIVATE_KEY.test(text)
}

function toPem(label: string, der: Uint8Array): string {
  const lines = btoa(String.fromCharCode(...der)).match(/.{1,64}/g)!
  return `-----BEGIN ${label}-----\n${lines.join('\n')}\n-----END ${label}-----\n`
}

/** 不是 P-384 公鑰回 null；回傳值只含通過檢查的位元組。 */
export function parsePublicKey(text: string): string | null {
  const match = looksLikePrivateKey(text) ? null : PUBLIC_PEM.exec(text.trim())
  if (!match) return null

  let der: Uint8Array
  try {
    der = Uint8Array.from(atob(match[1]!.replace(/\s/g, '')), c => c.charCodeAt(0))
  }
  catch {
    return null
  }
  const hex = Array.from(der, b => b.toString(16).padStart(2, '0')).join('')
  return der.length === SPKI_LENGTH && hex.startsWith(SPKI_PREFIX) ? toPem('PUBLIC KEY', der) : null
}

export function checkPublicKey(text: string): string | null {
  if (!text.trim()) return '請產生金鑰對、下載私鑰並勾選已妥善保存，或貼上公鑰。'
  return parsePublicKey(text) ? null : '公鑰必須是 P-384 的 SPKI PEM（-----BEGIN PUBLIC KEY-----）。'
}

/** WebCrypto 只在安全情境（https 或 localhost）提供。 */
export function canGenerateSigningKey(): boolean {
  return globalThis.isSecureContext !== false && !!globalThis.crypto?.subtle
}

export async function generateSigningKey(): Promise<{ publicKey: string, privateKey: string }> {
  const pair = await crypto.subtle.generateKey(ALGORITHM, true, ['sign', 'verify'])
  const [spki, pkcs8] = await Promise.all([
    crypto.subtle.exportKey('spki', pair.publicKey),
    crypto.subtle.exportKey('pkcs8', pair.privateKey),
  ])
  return { publicKey: toPem('PUBLIC KEY', new Uint8Array(spki)), privateKey: toPem('PRIVATE KEY', new Uint8Array(pkcs8)) }
}
