# 本機練習環境

一個指令起好後端、參考 Gateway 與假的業務 API，附上可用的金鑰與權杖。寫好串接程式後直接打它，看回應就知道對錯。需要 docker、.NET SDK、Node 20+、curl、openssl。

**這裡產生的都是開發用機密**（權杖用版本庫裡公開的開發金鑰簽發）。不可用於其他環境，不要提交、不要貼給別人。所有埠只綁 `127.0.0.1`。

```bash
bash samples/sandbox/sandbox.sh up      # 啟動後留著；重複執行會沿用並換新權杖
bash samples/sandbox/sandbox.sh status  # 看各部分是否還在
bash samples/sandbox/sandbox.sh check   # 跑一輪正反案例，確認環境正常
bash samples/sandbox/sandbox.sh down    # 停掉並刪除資料與機密
```

## 拿設定

`up` 寫出 `samples/sandbox/.state/sandbox.json`（權限 600，不進版控）：

| 欄位 | 內容 |
|:--|:--|
| `urls` | 管理 API、Gateway、`validateKey` |
| `tenantId`、`consumerId` | 練習用的租戶與使用方 |
| `tokens`、`tokensExpireAt` | 各角色的 JWT。效期一小時，到期前自動改寫這個檔案，用時再讀 |
| `signatureKey` | `keyId` 與 `privateKeyPath`（P-384） |
| `bearerKey` | `keyId` 與 `rawKey` |
| `routes` | 方法、路徑前綴、scope、是否必須簽章 |
| `openapi` | 兩份 OpenAPI 的路徑 |

## 驗證自己的程式

程式呼叫業務 API 時只連 `urls.gateway`。呼叫順序見[串接指南](../../docs/api/README.md)，簽章直接用[簽章範例](../request-signing/README.md)。

| 做法 | 應得到 |
|:--|:--|
| 簽章後 `GET`／`POST /orders` | 200，本文是業務 API 收到的方法、路徑、位元組數與 `tenantId` |
| `Authorization: Bearer <rawKey>` 呼叫 `GET /payments` | 200 |
| 同一份簽章送第二次 | 401 `SIGNATURE_REPLAYED`（重試要重新簽） |
| 簽章後改內容 | 401 `CONTENT_DIGEST_MISMATCH` |
| 用簽章金鑰呼叫 `/payments` | 403 `SCOPE_INSUFFICIENT` |

錯誤回應是 `{"errorCode":"…"}`。`SIGNATURE_INVALID` 的常見原因見簽章範例的 README。

寫 Gateway 的團隊可直接用 `tokens.KeyValidator` 呼叫 `urls.validateKey`。

## 限制

- Gateway 是參考實作，不做限流與快取。業務 API 是只回報收到內容的替身。
- 埠是 38080、38090、38091、35432、35672、35673、36379。被占用時用 `SANDBOX_API_PORT`、`SANDBOX_GATEWAY_PORT`、`SANDBOX_UPSTREAM_PORT`、`SANDBOX_POSTGRES_PORT`、`SANDBOX_RABBITMQ_PORT`、`SANDBOX_RABBITMQ_UI_PORT`、`SANDBOX_REDIS_PORT` 換。
- 一個工作目錄一套環境。電腦重開後先 `down` 再 `up`。
- 第一次啟動要建映像檔，約 8 分鐘；之後約 15 秒。`down` 會保留映像檔。
- 啟動失敗會清掉這次建立的東西；紀錄會印在畫面上。
