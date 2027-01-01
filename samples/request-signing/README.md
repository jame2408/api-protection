# 請求簽章範例

依 `docs/adr/adr-037-http-message-signatures.md` 的 profile（RFC 9421 `ecdsa-p384-sha384`、RFC 9530 `Content-Digest`）。這裡是參考實作，不是產品：不在主 solution 內，也不由 `scripts/ci-checks.sh` 建置。

| 路徑 | 內容 |
|:---|:---|
| `csharp/Client/` | `RequestSigningHandler`（`DelegatingHandler`，只用 BCL）與命令列工具 |
| `csharp/Gateway/` | 參考 Gateway |
| `node/` | Node 用戶端，使用 [`http-message-signatures`](https://github.com/dhensby/node-http-message-signatures)（ISC） |
| `vectors/` | 兩個用戶端共用的固定輸入、RFC 9421 的 signature base 向量與固定的 P-384 簽章（只含公鑰） |
| `verify.sh` | 對真後端的端到端驗證 |

要一個啟動後留著、可以對它測自己串接程式的環境，用 [`../sandbox/`](../sandbox/README.md)。

```bash
dotnet test samples/request-signing/csharp/Tests
(cd samples/request-signing/node && npm ci && npm test)
bash samples/request-signing/verify.sh
```

`verify.sh` 需要 docker；用法與副作用見檔頭註解。

## 接入步驟

1. 在自己的環境產生 P-384 金鑰對。P-256 金鑰會被拒絕（ADR-055）。私鑰不離開這台機器。

   ```bash
   openssl ecparam -name secp384r1 -genkey -noout -out private.pem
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
| | 簽章是 DER 格式。要的是 96 bytes 的 r‖s（Node：`dsaEncoding: 'ieee-p1363'`） |
| | `Content-Type` 在簽章後又被 HTTP 函式庫改寫（例如補上 `charset`） |
| | `keyid` 錯誤、公私鑰不成對，或簽了不在清單內的元件 |
| `SIGNATURE_REPLAYED` | 原樣重送了同一個簽章 |
| `CONTENT_DIGEST_MISMATCH` | 簽章正確，但實際送到的內容與 `Content-Digest` 不同（壓縮、重新序列化、編碼轉換） |
| `SIGNATURE_REQUIRED` | 用 Bearer 金鑰呼叫需要簽章的 scope |
| `SIGNATURE_MISSING`（Gateway） | 沒帶 `Signature-Input`／`Signature` 也沒帶 Bearer 金鑰、簽章標頭只帶了一個，或中途被代理移除 |
| `PATH_NOT_ALLOWED`（Gateway） | 路徑含上游可能解讀成別的路徑的寫法，或大小寫與某條較嚴格的規則只差一點；見「路徑與 scope 的對應」 |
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
- `vectors/` 內的公鑰只供測試驗章，私鑰已丟棄，不可拿去登記。`rfc9421.json` 的 `test-key-ecc-p256` 只是 RFC 原文的 `keyid` 字串；RFC 沒有 P-384 向量，公鑰與簽章由本專案產生。

## Gateway 的義務

Gateway 呼叫 `validate-key` 的權杖用 `KeyValidator` 角色（`Gateway:ServiceToken`，或每次呼叫重讀的 `Gateway:ServiceTokenFile`），這個角色不能呼叫其他端點。

`validate-key` 只能相信 Gateway 給的事實（ADR-037 §4）。參考 Gateway 的做法：

| 義務 | 做法 |
|:---|:---|
| `authority` 是對外主機名稱 | 由設定 `Gateway:PublicAuthority` 指定，小寫、不含預設埠；不取自 `X-Forwarded-Host` |
| `environment` 是自己服務的環境 | 必填設定 `Gateway:Environment`（`Sandbox` 或 `Production`），沒設或值不對就拒絕啟動；不取自使用方的請求。與金鑰的環境不同時回 403 `ENVIRONMENT_MISMATCH` |
| `path`、`query` 是原始值 | 取 `RawTarget`，不用解碼後的 `Request.Path`；轉發時也停用 `Uri` 正規化 |
| `bodySha256` 自己算 | 邊收邊算，超過 `Gateway:MaxBodyBytes`（預設 1 MiB）回 413 |
| 通過前不轉發 | `validate-key` 逾時或非 200 一律 503 |

另外：路徑沒有對到 `Gateway:Routes` 就拒絕（404）；轉發只帶簽到的內容與白名單標頭，身分標頭（`X-Tenant-Id` 等）由 Gateway 覆寫；驗證結果一律不快取。沒有簽章標頭時接受 `Authorization: Bearer <金鑰>`（做法依 SOP-04 步驟 4、5，金鑰不轉給上游）。限流（回應的 `rateLimitConfig`）不在範例範圍。前面還有負載平衡器時，`sourceIp` 要改由只信任已知代理的 `ForwardedHeaders` 取得。

### 路徑與 scope 的對應

`requestedScope` 由 Gateway 依路徑決定。簽章只保證路徑沒被改過，不保證 Gateway 與上游把它讀成同一個資源：持有 `orders:read` 金鑰的人可以自己簽一個合法的 `/orders/%65xport`，Gateway 看成一般訂單、上游解碼後執行匯出。所以參考 Gateway 在呼叫驗證前就以 400 拒絕：

| 拒絕 | 例子 | 上游可能讀成 |
|:---|:---|:---|
| 編碼 unreserved 字元（英數與 `-._~`） | `/orders/%65xport` | `/orders/export` |
| 小寫或不完整的百分比編碼 | `%c3%a9`、`%zz` | 與大寫形式同一資源，或各家自行解讀 |
| 編碼的 `/`、`\`、`%`、控制字元 | `%2F`、`%2565`、`%00` | 多一層路徑、二次解碼或截斷 |
| `;`（原文或編碼） | `/orders/..;/admin` | `/admin`（先去掉路徑參數再正規化） |
| `.`／`..` 區段、`//`、`\` | `/orders//export` | 合併或正規化後的另一條路徑 |

多條規則符合時取最長的 `PathPrefix`，與設定順序無關。`Gateway:CaseInsensitiveUpstream`（預設 `true`）讓 `/orders/EXPORT` 不會因為只符合較寬的 `/orders` 而以 `orders:read` 放行：不分大小寫比對到更嚴格的規則時直接拒絕。只有確定上游區分大小寫時才設為 `false`。

這份清單無法涵蓋所有上游的解讀方式（例如部分伺服器會忽略區段結尾的點或空白）。接上自己的上游前，確認它的正規化規則；能讓上游自行再檢查一次權限時更好。

### 反例：抄 header 不算雜湊

```csharp
// 錯誤：把使用方宣稱的摘要當成自己算的結果。
bodySha256 = request.Headers["Content-Digest"].ToString()["sha-256=:".Length..^1];
```

攻擊者攔到一個合法請求後，保留所有標頭、只換掉內容：簽章仍然正確（簽的是 `Content-Digest` 的字串），抄出來的雜湊也與它相符，竄改後的內容就通過了。`Content-Digest` 只是使用方的宣稱，唯有 Gateway 對實際收到的位元組計算出的值能證明內容沒被換掉。`csharp/Tests/GatewayTests.cs` 的 `TamperedBody_IsReportedByItsOwnHashNotTheHeader` 驗證這一點。

## 跨語言注意

`Uri`（.NET）與 `URL`（Node）對少數輸入的正規化不同，例如路徑中不必要的 percent-encoding（`%41`）。簽章與送出用的是同一個函式庫的結果，所以各自一致；自行拼接請求時，請送出與簽章完全相同的字串。參考 Gateway 不接受這類編碼（見「路徑與 scope 的對應」）。
