// RFC 9421 簽章用戶端（ADR-037 §3 的 profile）。signature base 的組裝交給 http-message-signatures。
import { createHash, createPrivateKey, randomBytes } from 'node:crypto';
import library from 'http-message-signatures';

const { httpbis, createSigner } = library;
const TAG = 'apikeymgmt-v1';

function toP256Key(privateKey) {
  const key = typeof privateKey === 'string' || Buffer.isBuffer(privateKey) ? createPrivateKey(privateKey) : privateKey;
  if (key.asymmetricKeyType !== 'ec' || key.asymmetricKeyDetails.namedCurve !== 'prime256v1') {
    throw new TypeError('Only P-256 private keys are supported.');
  }
  return key;
}

/**
 * 回傳要送出的標頭與 signature base（除錯比對用）。每次呼叫都是新的 created 與 nonce，重試要重新呼叫。
 * body 為字串時以 UTF-8 編碼；送出時必須用同一份位元組。
 */
export async function signRequest({ method, url, headers = {}, body }, { keyId, privateKey, created, nonce }) {
  const content = body === undefined || body === null ? Buffer.alloc(0) : Buffer.from(body);
  const outgoing = Object.fromEntries(
    Object.entries(headers).filter(
      ([name]) => !['signature', 'signature-input', 'content-digest'].includes(name.toLowerCase()),
    ),
  );
  const fields = ['@method', '@authority', '@path', '@query'];

  if (content.length > 0) {
    if (!Object.keys(outgoing).some((name) => name.toLowerCase() === 'content-type')) {
      outgoing['content-type'] = 'application/octet-stream';
    }
    outgoing['content-digest'] = `sha-256=:${createHash('sha256').update(content).digest('base64')}:`;
    fields.push('content-type', 'content-digest');
  }

  const signer = createSigner(toP256Key(privateKey), 'ecdsa-p256-sha256');
  let signatureBase;
  const signed = await httpbis.signMessage(
    {
      key: {
        sign: (data) => {
          signatureBase = data.toString();
          return signer.sign(data);
        },
      },
      name: 'sig1',
      fields,
      params: ['created', 'nonce', 'keyid', 'tag'],
      paramValues: {
        created: created === undefined ? new Date() : new Date(created * 1000),
        nonce: nonce ?? randomBytes(16).toString('base64url'),
        keyid: keyId,
        tag: TAG,
      },
    },
    { method: method.toUpperCase(), url: new URL(url), headers: outgoing },
  );

  return { headers: signed.headers, signatureBase };
}

/** fetch 的簽章版本。不跟隨重新導向：同一個簽章不該被送到另一個網址。 */
export async function signedFetch(url, init, credentials) {
  const { method = 'GET', headers = {}, body } = init ?? {};
  const upper = method.toUpperCase();
  const signed = await signRequest(
    { method: upper, url, headers: Object.fromEntries(new Headers(headers)), body },
    credentials,
  );
  return fetch(url, {
    ...init,
    method: upper,
    headers: signed.headers,
    body: body === undefined || body === null ? undefined : Buffer.from(body),
    redirect: 'manual',
  });
}
