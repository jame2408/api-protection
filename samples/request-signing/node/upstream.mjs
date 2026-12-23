// verify.sh 用的上游替身：回報實際收到的東西。
import { createServer } from 'node:http';

createServer((req, res) => {
  let bytes = 0;
  req.on('data', (chunk) => {
    bytes += chunk.length;
  });
  req.on('end', () => {
    res.writeHead(200, { 'content-type': 'application/json' });
    res.end(JSON.stringify({ method: req.method, url: req.url, bytes, tenantId: req.headers['x-tenant-id'] }));
  });
}).listen(Number(process.env.PORT), '127.0.0.1');
