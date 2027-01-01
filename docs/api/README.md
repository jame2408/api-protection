# 串接指南

給要串接本系統的團隊與其 AI 工具。這裡說明呼叫順序；欄位、狀態碼與錯誤碼以 OpenAPI 為準，圖中的英文名稱（例如 `CreateApiKey`）是 OpenAPI 的 `operationId`。

| 檔案 | 用途 |
|:--|:--|
| [`integration.openapi.json`](integration.openapi.json) | 使用 API 的團隊、Gateway、洩漏掃描與偵測工具 |
| [`admin.openapi.json`](admin.openapi.json) | 平台與資安管理員 |

## 先確認你是誰

| 你是 | 看哪幾段 | 操作步驟與驗收 |
|:--|:--|:--|
| 呼叫業務 API 的團隊 | 1、2、4、5 | [SOP-13](../sop/sop-13-api-consumer-onboarding.md) |
| Gateway 團隊 | 2、3、5 | [SOP-04](../sop/sop-04-gateway-integration.md) |

兩種憑證不能混用：

| 憑證 | 從哪裡來 | 用在哪裡 |
|:--|:--|:--|
| JWT | 公司的身分提供者（IdP） | 呼叫本系統：管理 API 與 `validate-key` |
| API 金鑰（簽章金鑰或 Bearer 金鑰） | 本系統的 `CreateApiKey` | 呼叫 Gateway 後面的業務 API |

呼叫業務 API 的程式不會直接連到本系統，只連到 Gateway。

## 1. 取得金鑰

金鑰分兩種。建議用**簽章金鑰**：私鑰留在使用方，不隨請求送出。Bearer 金鑰每次都要送出完整金鑰，只用在做不到簽章的情況。

```mermaid
sequenceDiagram
    autonumber
    participant U as 使用方
    participant I as IdP
    participant S as 本系統（管理 API）
    U->>I: 登入
    I-->>U: JWT（角色 TenantAdmin 或 Consumer）
    U->>S: ListScopes、GetKeyPolicy
    S-->>U: 可用的 scope、各環境的最長效期
    alt 簽章金鑰（建議）
        U->>U: 產生 P-384 金鑰對，私鑰留在自己這裡
        U->>S: CreateApiKey（credentialType 為 Signature，附 publicKey）
        S-->>U: 201，keyId（沒有 rawKey）
    else Bearer 金鑰
        U->>S: CreateApiKey（credentialType 為 Bearer）
        S-->>U: 201，keyId 與 rawKey（只出現這一次）
    end
    U->>U: 存進機密管理工具
    opt 限制來源 IP
        U->>S: UpdateKeyIpAllowlist
        S-->>U: 200
    end
```

建立簽章金鑰的請求內容：

<!-- example: CreateApiKey -->
```json
{
  "name": "order-sync-2027",
  "environment": "Production",
  "scopes": ["orders:read"],
  "expiresAt": "2027-04-01T00:00:00Z",
  "credentialType": "Signature",
  "publicKey": "-----BEGIN PUBLIC KEY-----\n…\n-----END PUBLIC KEY-----\n"
}
```

- 呼叫前要先有租戶與 Consumer，見 SOP-13 步驟 1 到 3。
- scope 屬於別的團隊時，先用 `RequestAccess` 申請，對方以 `ApproveAccessGrant` 核准後，把 `grantId` 帶進 `CreateApiKey`。
- `CreateApiKey` 逾時沒收到回應時，先用 `ListConsumerKeys` 查有沒有建立成功，不要直接重送。Bearer 金鑰已建立但沒收到 `rawKey` 時無法找回，撤銷後另取名稱重建。

## 2. 簽章後呼叫業務 API

```mermaid
sequenceDiagram
    autonumber
    participant C as 使用方程式
    participant G as Gateway
    participant S as 本系統（validate-key）
    participant B as 業務 API
    C->>C: 決定最終的網址與內容
    C->>C: 有內容時計算 Content-Digest（SHA-256）
    C->>C: 產生新的 nonce 與 created，用私鑰簽章
    C->>G: 請求，帶 Signature-Input、Signature、Content-Digest
    G->>S: ValidateKey（見第 3 段）
    alt 通過
        S-->>G: valid 為 true
        G->>B: 轉發
        B-->>G: 回應
        G-->>C: 回應
    else 不通過
        S-->>G: valid 為 false
        G-->>C: 401 或 403
    end
    opt 逾時或 503，要重試
        C->>C: 換新的 nonce 與 created，重新簽章
        C->>G: 送出重新簽章的請求
    end
```

- 直接用[簽章範例](../../samples/request-signing/README.md)的 C# 或 Node 程式，不要自己組簽章字串。要簽哪些欄位見 [API 規格 §4.1](../design/api-spec.md#41-post-apiinternalv1validate-key--金鑰驗證)。
- 同一個簽章只能用一次。原樣重送會得到 `SIGNATURE_REPLAYED`。
- `created` 只接受現在的 300 秒前到 60 秒後，主機要校時。
- 簽章不能防止業務重複執行，例如重複下單。這要靠業務 API 自己的冪等設計。
- 用 Bearer 金鑰時沒有簽章步驟，改帶 `Authorization: Bearer <完整金鑰>`。

## 3. Gateway 驗證每個請求

```mermaid
sequenceDiagram
    autonumber
    participant C as 使用方程式
    participant G as Gateway
    participant I as IdP
    participant S as 本系統（validate-key）
    participant B as 業務 API
    G->>I: 以 client credentials 取得權杖
    I-->>G: JWT（角色 KeyValidator），重複使用到快過期
    C->>G: 請求
    G->>G: 依路徑決定 requestedScope，路徑寫法有歧義就拒絕
    opt 簽章請求
        G->>G: 對實際收到的內容計算 bodySha256
    end
    G->>S: ValidateKey（apiKey 或 signature、sourceIp、requestedScope、environment）
    alt HTTP 200 且 valid 為 true
        S-->>G: keyId、tenantId、consumerId、rateLimitConfig、cacheable
        G->>G: 依 rateLimitConfig 限流，超過回 429
        G->>B: 覆寫身分標頭後轉發
        B-->>G: 回應
        G-->>C: 回應
    else HTTP 200 且 valid 為 false
        S-->>G: errorCode、httpStatusHint
        G-->>C: httpStatusHint 的狀態碼（401 或 403）
    else 其他狀態、逾時或連不上
        G-->>C: 503，不放行
    end
```

簽章請求的驗證內容：

<!-- example: ValidateKey -->
```json
{
  "signature": {
    "method": "POST",
    "authority": "api.example.com",
    "path": "/orders",
    "query": "?dryRun=1",
    "contentType": "application/json",
    "contentDigest": "sha-256=:…:",
    "bodySha256": "<Gateway 自己計算的 SHA-256，Base64>",
    "signatureInput": "<Signature-Input 標頭原值>",
    "signature": "<Signature 標頭原值>"
  },
  "sourceIp": "203.0.113.10",
  "requestedScope": "orders:write",
  "environment": "Production"
}
```

Bearer 金鑰的驗證內容：

<!-- example: ValidateKey -->
```json
{
  "apiKey": "<使用方的完整金鑰>",
  "sourceIp": "203.0.113.10",
  "requestedScope": "orders:write",
  "environment": "Production"
}
```

四件事做錯會讓保護失效：

1. **只有「HTTP 200 且 `valid` 為 `true`」才放行。** 驗證失敗也是 HTTP 200，只看狀態碼會全部放行。
2. **`requestedScope`、`environment`、`authority` 由 Gateway 自己的設定決定**，不取自使用方的請求。
3. **`bodySha256` 由 Gateway 自己計算**，不抄 `Content-Digest` 標頭。
4. **`cacheable` 為 `false` 時不快取。** 要快取其他結果，必須先做好第 5 段的清除。

## 4. 輪替金鑰

輪替是換憑證，**不會延長到期日**。金鑰快到期時改用 `CreateApiKey` 建新的，換用後再撤銷舊的。

```mermaid
sequenceDiagram
    autonumber
    participant U as 使用方
    participant S as 本系統（管理 API）
    participant G as Gateway
    opt 簽章金鑰
        U->>U: 產生新的 P-384 金鑰對
    end
    U->>S: RotateKey（gracePeriod，簽章金鑰另附新的 publicKey）
    S-->>U: oldKey（Rotating、graceDeadline）與 newKey
    U->>U: 保存新金鑰（Bearer 的 newKey.rawKey 只出現這一次）
    Note over U,G: 寬限期內新舊兩把都有效
    U->>U: 部署新金鑰
    U->>G: 用新金鑰呼叫業務 API
    G-->>U: 成功
    U->>S: GetKey（舊金鑰）
    S-->>U: lastUsedAt 不再更新，代表已全部換完
    Note over S: 到 graceDeadline，舊金鑰失效並轉為 Revoked
    S-)G: 事件 KeyGracePeriodExpired
```

<!-- example: RotateKey -->
```json
{
  "gracePeriod": "PT24H",
  "publicKey": "-----BEGIN PUBLIC KEY-----\n…\n-----END PUBLIC KEY-----\n"
}
```

- 新金鑰沿用 scope、到期日、IP 白名單與限流，但 `keyId` 不同。簽章的 `keyid` 要一起換。
- 寬限期內新金鑰有問題時，把程式改回舊金鑰即可。
- 懷疑外洩時不要輪替，直接撤銷：寬限期內舊金鑰仍然有效。

## 5. 撤銷金鑰

```mermaid
sequenceDiagram
    autonumber
    participant A as 租戶或資安管理員
    participant S as 本系統
    participant Q as RabbitMQ
    participant G as Gateway
    participant C as 持有金鑰的人
    A->>S: RevokeKey（reason）
    S-->>A: 200，已撤銷，無法復原
    Note over S: 從這時起 validate-key 回 KEY_REVOKED
    S-)Q: 事件 KeyRevoked
    Q-)G: 事件 KeyRevoked
    G->>G: 清除這個 keyId 的快取
    C->>G: 用已撤銷的金鑰呼叫
    G->>S: ValidateKey
    S-->>G: valid 為 false，KEY_REVOKED
    G-->>C: 401
```

- 沒有快取的 Gateway 在撤銷後的下一個請求就會擋下。有快取的 Gateway 收到事件並清除後才會擋下，所以一定要訂閱事件，斷線時也要清空快取。要處理的事件見 [SOP-04 步驟 11 到 13](../sop/sop-04-gateway-integration.md)。
- `Consumer` 角色不能撤銷，要找租戶管理員。
- 只是先停用、之後可能恢復時用 `SuspendKey`，恢復用 `ResumeKey`。
- 洩漏掃描工具用 `RevokeLeakedKeys`，不需要知道租戶。

## 出錯時

先看 `errorCode`，再到 OpenAPI 檔案根層的 `x-error-codes` 查原因、下一步與能不能重試：

| `retry` | 怎麼做 |
|:--|:--|
| `never` | 不要重試，照 `nextStep` 處理 |
| `after-delay` | 等 `Retry-After` 秒後用原請求重送 |
| `reload-first` | 重新讀取目前狀態，確認仍要做再送 |
| `fix-input` | 修正輸入後再送 |
| `re-sign` | 換新的 `nonce` 與 `created`，重新簽章後再送 |
| `new-token` | 取得新的權杖後再送 |

| 呼叫對象 | 錯誤碼在哪裡 |
|:--|:--|
| 管理 API | HTTP 狀態不是 2xx，本文有 `errorCode` |
| `validate-key` | HTTP 200 而 `valid` 是 `false`，本文有 `errorCode`。400、401、403 是 Gateway 自己的請求或權杖有問題，不是使用方的金鑰有問題 |
| 業務 API | 格式由 Gateway 決定。常見錯誤碼見 [SOP-13 步驟 7](../sop/sop-13-api-consumer-onboarding.md) |

## 在本機試

[練習環境](../../samples/sandbox/README.md)用一個指令起好本系統、參考 Gateway 與假的業務 API，並附上可用的金鑰。寫好的程式直接打它，就知道對不對：

```bash
bash samples/sandbox/sandbox.sh up
```

## 交給 AI 工具時

把這一頁、`integration.openapi.json` 與[簽章範例](../../samples/request-signing/README.md)一起提供，並說明你是「呼叫業務 API 的團隊」還是「Gateway 團隊」。請它用練習環境驗證寫好的程式。除了練習環境產生的開發用機密，不要提供任何金鑰、私鑰或權杖。

## 給 AI 代理人的金鑰怎麼設定

AI 代理人自己呼叫業務 API 時，它可能讀到惡意內容而送出你沒要求的請求。金鑰要設成即使被濫用，影響也有限：

- **一個代理人一把金鑰**，掛在自己的 Consumer 底下。出事時只撤銷這一把，紀錄也分得清楚。
- **用簽章金鑰**，私鑰由執行環境保管與簽章，不放進提示或對話。
- **scope 只給需要的**，優先只給讀取。不可復原的操作（付款、刪除）由業務 API 另外要求人確認。
- **到期時間設短**，例如 30 天，到期前換新。
- **設定 IP 白名單與較低的限流**。限流由 Gateway 執行。
- **先用 `Sandbox`**，確認行為後再給 `Production`。

## 讓 AI 代理人操作管理 API

讓 AI 代理人直接呼叫管理 API 時，它要用自己的 OAuth client 由你登入授權（接入步驟見 [SOP-02](../sop/sop-02-identity-provider.md)），**不要把你的權杖貼給它**。它只能呼叫 OpenAPI 說明標示「AI 代理人：可呼叫」的端點，只能變更 `Sandbox` 的簽章金鑰，稽核會同時記下你與它。
