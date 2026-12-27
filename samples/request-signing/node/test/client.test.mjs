import assert from 'node:assert/strict';
import { createPublicKey, generateKeyPairSync, verify } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { test } from 'node:test';
import library from 'http-message-signatures';
import { signRequest, signedFetch } from '../client.mjs';

const load = (name) => JSON.parse(readFileSync(new URL(`../../vectors/${name}`, import.meta.url), 'utf8'));
const profile = load('profile.json');
const rfc = load('rfc9421.json');

const verifyP1363 = (publicKey, base, signature) =>
  verify('sha384', Buffer.from(base), { key: publicKey, dsaEncoding: 'ieee-p1363' }, signature);
const p384 = () => generateKeyPairSync('ec', { namedCurve: 'P-384' });

for (const vector of profile.cases) {
  test(`signature base 與共用向量逐字相同：${vector.name}`, async () => {
    const { publicKey, privateKey } = p384();
    const headers = vector.contentType ? { 'content-type': vector.contentType } : {};

    const signed = await signRequest(
      { method: vector.method, url: vector.url, headers, body: vector.body },
      { keyId: profile.keyId, privateKey, created: profile.created, nonce: profile.nonce },
    );

    const expected = vector.signatureBase.join('\n');
    assert.equal(signed.signatureBase, expected);
    const signature = Buffer.from(/^sig1=:(.+):$/.exec(signed.headers.Signature)[1], 'base64');
    assert.equal(signature.length, 96);
    assert.ok(verifyP1363(publicKey, expected, signature));
    assert.equal(signed.headers['Signature-Input'], `sig1=${expected.split('"@signature-params": ')[1]}`);
  });
}

for (const vector of rfc.cases) {
  test(`RFC 9421 向量驗章：${vector.name}`, () => {
    const signature = Buffer.from(vector.signature, 'base64');
    assert.ok(verifyP1363(createPublicKey(rfc.publicKey), vector.signatureBase, signature));
    assert.ok(!verifyP1363(createPublicKey(rfc.publicKey), `${vector.signatureBase} `, signature));
  });
}

// .NET 簽、Node 驗。反方向（Node 簽、.NET 驗）由兩端共用的 rfc9421.json 涵蓋。
test('驗得過 .NET 產生的簽章', () => {
  const vector = load('dotnet-p384.json');
  const signature = Buffer.from(vector.signature, 'base64');

  assert.equal(signature.length, 96);
  assert.ok(verifyP1363(createPublicKey(vector.publicKey), vector.signatureBase, signature));
  assert.ok(!verifyP1363(createPublicKey(vector.publicKey), `${vector.signatureBase} `, signature));
});

// 上面只驗原文列出的字串；這裡讓套件從訊息本身推導，確認它對 RFC 的理解與向量一致。
test('套件由 RFC 訊息推導出的 signature base 與原文一致', () => {
  const vector = rfc.cases.find((c) => c.label === 'ttrp');
  const clientCert = vector.components.find(([name]) => name === 'client-cert')[1];
  const lines = library.httpbis.createSignatureBase(
    { fields: vector.components.map(([name]) => name) },
    {
      method: 'POST',
      url: 'https://service.internal.example/foo?param=Value&Pet=dog',
      headers: { 'Client-Cert': clientCert },
    },
  );
  lines.push(['"@signature-params"', [vector.signatureParams]]);

  assert.equal(library.httpbis.formatSignatureBase(lines), vector.signatureBase);
});

test('每次簽章使用新的 nonce，預設 nonce 至少 128 bit', async () => {
  const { privateKey } = p384();
  const request = { method: 'GET', url: 'https://api.example.com/orders' };
  const nonceOf = async () =>
    /;nonce="([A-Za-z0-9_-]+)"/.exec(
      (await signRequest(request, { keyId: 'k', privateKey })).headers['Signature-Input'],
    )[1];

  const [first, second] = [await nonceOf(), await nonceOf()];

  assert.ok(first.length >= 22);
  assert.notEqual(first, second);
});

test('拒絕 P-256 私鑰', async () => {
  const { privateKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });

  await assert.rejects(signRequest({ method: 'GET', url: 'https://api.example.com/' }, { keyId: 'k', privateKey }));
});

test('signedFetch 送出的位元組與簽章一致，且不跟隨重新導向', async (t) => {
  const { privateKey } = p384();
  const received = [];
  const server = createServer((req, res) => {
    const chunks = [];
    req.on('data', (chunk) => chunks.push(chunk));
    req.on('end', () => {
      received.push({ url: req.url, headers: req.headers, body: Buffer.concat(chunks).toString() });
      res.writeHead(307, { location: '/elsewhere' }).end();
    });
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  t.after(() => server.close());

  const response = await signedFetch(
    `http://127.0.0.1:${server.address().port}/orders?a=1`,
    { method: 'post', body: '{"note":"訂單"}', headers: { 'content-type': 'application/json' } },
    { keyId: 'k', privateKey },
  );

  assert.equal(response.status, 307);
  assert.equal(received.length, 1);
  assert.equal(received[0].body, '{"note":"訂單"}');
  assert.equal(
    received[0].headers['content-digest'],
    'sha-256=:iEb/VILZM4pHuOwt0djm3N+js4G+t4geZ9IXuuk1jus=:',
  );
  assert.ok(received[0].headers['signature-input'].startsWith('sig1=("@method"'));
});
