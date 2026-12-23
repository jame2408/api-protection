# 請求簽章範例

依 `docs/adr/adr-037-http-message-signatures.md` 的 profile（RFC 9421 `ecdsa-p256-sha256`、RFC 9530 `Content-Digest`）。這裡是參考實作，不是產品：不在主 solution 內，也不由 `scripts/ci-checks.sh` 建置。

| 路徑 | 內容 |
|:---|:---|
| `csharp/Client/` | `RequestSigningHandler`（`DelegatingHandler`，只用 BCL）與命令列工具 |
| `csharp/Gateway/` | 參考 Gateway |
| `node/` | Node 用戶端，使用 [`http-message-signatures`](https://github.com/dhensby/node-http-message-signatures)（ISC） |
| `vectors/` | 兩個用戶端共用的固定輸入，以及 RFC 9421 的測試向量（只含公鑰） |
| `verify.sh` | 對真後端的端到端驗證 |

```bash
dotnet test samples/request-signing/csharp/Tests
(cd samples/request-signing/node && npm ci && npm test)
bash samples/request-signing/verify.sh   # 需要 docker；用法與副作用見檔頭註解
```

## 接入步驟

1. 在自己的環境產生 P-256 金鑰對。私鑰不離開這台機器。

   ```bash
   openssl ecparam -name prime256v1 -genkey -noout -out private.pem
   openssl ec -in private.pem -pubout -out public.pem
   ```

2. 建立金鑰時送 `"credentialType": "Signature"` 與 `publicKey`（`public.pem` 的內容），記下回應的 `keyId`。這種金鑰沒有 `rawKey`。
3. 用戶端簽章後送出。

   ```csharp
   using var key = ECDsa.Create();
   key.ImportFromPem(await File.ReadAllTextAsync(privateKeyPath, cancel));

   var client = new HttpClient(new RequestSigningHandler(keyId, key)
   {
       InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false },
   });
   ```

   ```js
   import { signedFetch } from './client.mjs';

   const response = await signedFetch(url, { method: 'POST', body, headers: { 'content-type': 'application/json' } },
     { keyId, privateKey: readFileSync(privateKeyPath, 'utf8') });
   ```

要簽的內容：`@method`、`@authority`、`@path`、`@query`，有內容時加 `content-type` 與 `content-digest`；參數為 `created`、`nonce`、`keyid`、`tag="apikeymgmt-v1"`。送出的每一個位元組都要與簽的一致，所以先序列化內容，再簽，再送同一份。

## 常見失敗原因

先比對 signature base：`RequestSigningHandler.SignAsync` 與 `signRequest` 都會回傳它（不含祕密）。

| 看到的結果 | 常見原因 |
|:---|:---|
| `SIGNATURE_INVALID` | 時鐘偏差（`created` 早於 300 秒前或晚於 60 秒後） |
| | 簽的主機名稱不是對外的那一個，或保留了預設埠（`:443`、`:80`） |
| | path 或 query 簽的是解碼後的值，或中途有代理改寫 |
| | 沒有 query 時 `@query` 要寫成單一個 `?` |
| | 簽章是 DER 格式。要的是 64 bytes 的 r‖s（Node：`dsaEncoding: 'ieee-p1363'`） |
| | `Content-Type` 在簽章後又被 HTTP 函式庫改寫（例如補上 `charset`） |
| | `keyid` 錯誤、公私鑰不成對，或簽了不在清單內的元件 |
| `SIGNATURE_REPLAYED` | 原樣重送了同一個簽章 |
| `CONTENT_DIGEST_MISMATCH` | 簽章正確，但實際送到的內容與 `Content-Digest` 不同（壓縮、重新序列化、編碼轉換） |
| `SIGNATURE_REQUIRED` | 用 Bearer 金鑰呼叫需要簽章的 scope |
| `SIGNATURE_MISSING`（Gateway） | 沒帶 `Signature-Input`／`Signature`，或中途被代理移除 |
| `PATH_NOT_ALLOWED`（Gateway） | 路徑含 `.`／`..` 區段，或編碼過的 `/`、`\` |
| `CONTENT_ENCODING_NOT_SUPPORTED`（Gateway） | 帶了 `Content-Encoding`；它不在簽章範圍內，參考 Gateway 不收 |

## 重試必須重新簽章

nonce 只能用一次。逾時後照原樣重送會得到 `SIGNATURE_REPLAYED`，即使第一次其實沒有處理成功。

- C#：重試用的 handler 放在 `RequestSigningHandler` 外層，每次嘗試都會重新簽。
- Node：重試時重新呼叫 `signedFetch`。
- 不要讓 HTTP 函式庫自動跟隨重新導向，否則同一個簽章會被送到另一個網址。
- 重新簽章只解決傳輸層。業務上避免重複執行（例如重複下單）要靠業務 API 的冪等鍵。

## 時鐘

伺服器接受 `created` 在現在的 300 秒前到 60 秒後。簽章端需啟用 NTP；容器與虛擬機暫停後恢復時特別容易偏移。不要靠放大重試次數解決時間錯誤。

## 私鑰保管

- 每個使用方、每個環境各自一把；不要跨服務共用，也不要傳給別人（包括本系統的管理者）。
- 放在祕密管理服務、HSM 或 OS 金鑰庫；落地成檔案時限制讀取權限，不進版本控制、映像檔與日誌。
- 外洩時撤銷金鑰；定期以新公鑰輪替，寬限期內新舊並行。
- `vectors/rfc9421.json` 引用的 `test-key-ecc-p256` 是 RFC 公開的測試金鑰，任何人都有它的私鑰，不可使用。

## Gateway 的義務

`validate-key` 只能相信 Gateway 給的事實（ADR-037 §4）。參考 Gateway 的做法：

| 義務 | 做法 |
|:---|:---|
| `authority` 是對外主機名稱 | 由設定 `Gateway:PublicAuthority` 指定，小寫、不含預設埠；不取自 `X-Forwarded-Host` |
| `path`、`query` 是原始值 | 取 `RawTarget`，不用解碼後的 `Request.Path`；轉發時也停用 `Uri` 正規化 |
| `bodySha256` 自己算 | 邊收邊算，超過 `Gateway:MaxBodyBytes`（預設 1 MiB）回 413 |
| 通過前不轉發 | `validate-key` 逾時或非 200 一律 503 |

另外：路徑沒有對到 `Gateway:Routes` 就拒絕；轉發只帶簽到的內容與白名單標頭，身分標頭（`X-Tenant-Id` 等）由 Gateway 覆寫；簽章模式的驗證結果不快取。限流（回應的 `rateLimitConfig`）與 Bearer 金鑰不在範例範圍。前面還有負載平衡器時，`sourceIp` 要改由只信任已知代理的 `ForwardedHeaders` 取得。

### 反例：抄 header 不算雜湊

```csharp
// 錯誤：把使用方宣稱的摘要當成自己算的結果。
bodySha256 = request.Headers["Content-Digest"].ToString()["sha-256=:".Length..^1];
```

攻擊者攔到一個合法請求後，保留所有標頭、只換掉內容：簽章仍然正確（簽的是 `Content-Digest` 的字串），抄出來的雜湊也與它相符，竄改後的內容就通過了。`Content-Digest` 只是使用方的宣稱，唯有 Gateway 對實際收到的位元組計算出的值能證明內容沒被換掉。`csharp/Tests/GatewayTests.cs` 的 `TamperedBody_IsReportedByItsOwnHashNotTheHeader` 驗證這一點。

## 跨語言注意

`Uri`（.NET）與 `URL`（Node）對少數輸入的正規化不同，例如路徑中不必要的 percent-encoding（`%41`）。簽章與送出用的是同一個函式庫的結果，所以各自一致；自行拼接請求時，請送出與簽章完全相同的字串。
