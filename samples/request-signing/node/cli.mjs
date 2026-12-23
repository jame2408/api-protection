// 與 C# 版同一組參數。sign 只輸出標頭（可交給 curl -H @file）；send 實際送出。
import { readFileSync } from 'node:fs';
import { parseArgs } from 'node:util';
import { signRequest, signedFetch } from './client.mjs';

const { values, positionals } = parseArgs({
  allowPositionals: true,
  options: {
    url: { type: 'string' },
    'key-id': { type: 'string' },
    key: { type: 'string' },
    method: { type: 'string', default: 'GET' },
    'body-file': { type: 'string' },
    'content-type': { type: 'string', default: 'application/json' },
    created: { type: 'string' },
  },
});
const [command] = positionals;

if (!['sign', 'send'].includes(command) || !values.url || !values['key-id'] || !values.key) {
  console.error(
    'usage: cli.mjs sign|send --url <url> --key-id <id> --key <private.pem> [--method GET] '
    + '[--body-file <path>] [--content-type application/json] [--created <unix seconds>]',
  );
  process.exit(2);
}

const body = values['body-file'] ? readFileSync(values['body-file']) : undefined;
const headers = body ? { 'content-type': values['content-type'] } : {};
const credentials = {
  keyId: values['key-id'],
  privateKey: readFileSync(values.key, 'utf8'),
  created: values.created === undefined ? undefined : Number(values.created),
};

if (command === 'sign') {
  const signed = await signRequest({ method: values.method, url: values.url, headers, body }, credentials);
  for (const [name, value] of Object.entries(signed.headers)) {
    console.log(`${name}: ${value}`);
  }
} else {
  const response = await signedFetch(values.url, { method: values.method, headers, body }, credentials);
  console.log(`${response.status} ${await response.text()}`);
  process.exitCode = response.ok ? 0 : 1;
}
