# API 金鑰管理系統 — API Specification

> 欄位、狀態碼、錯誤碼與可用角色以 [`docs/api/`](../api) 的 OpenAPI 為準。本檔只寫 OpenAPI 表達不了的規則。

| 文件 | 給誰 |
|:-----|:-----|
| [`integration.openapi.json`](../api/integration.openapi.json) | 使用 API 的團隊（租戶管理員、Consumer），以及 Gateway、洩漏掃描與偵測工具 |
| [`admin.openapi.json`](../api/admin.openapi.json) | 平台與資安管理員（含管理介面的登入紀錄端點） |

呼叫順序與循序圖見[串接指南](../api/README.md)。

兩份都由程式產生（ADR-060），不手改。改了端點後重新產生並一起 commit：

```bash
UPDATE_OPENAPI=1 dotnet test backend/tests/FunctionalTests/ --filter "FullyQualifiedName~OpenApiDocumentTests"
```

測試會檢查檔案與程式一致，功能測試的回應也必須符合文件。下文的 `operationId` 用來在 OpenAPI 找到端點。

---

## 1. 概述

### 1.1 設計原則

1. **BC-Aligned** — Endpoint 按 Bounded Context 分群，URL 結構反映領域邊界
2. **Tenant-Scoped by Default** — 租戶資源掛在 `/tenants/{tenantId}/` 下；平台管理操作掛在 `/admin/`
3. **Resource + Action** — CRUD 使用標準 HTTP Method；狀態轉換使用 `POST /resource/{id}/{action}`
4. **Control Plane / Data Plane 分離** — 管理 API（低頻）與驗證 API（高頻）各自獨立，契約互不影響

### 1.2 版本策略

URL Path Versioning：`/api/v1/...`

- Major 版號在 URL 路徑
- Minor / Patch 以向後相容方式演進，不影響 URL
- 破壞性變更遞增版號（`/api/v2/`），舊版本維護至少 6 個月

### 1.3 Base URL

| 環境 | Base URL |
|:-----|:---------|
| Development | `https://localhost:5001/api/v1` |
| Staging | `https://api-stg.example.com/api/v1` |
| Production | `https://api.example.com/api/v1` |
| Data Plane (Internal) | `https://internal-api.example.com/api/internal/v1` |

**叢集內的傳輸加密：** API 用 Kestrel 的標準設定提供 HTTPS（`Kestrel__Endpoints__Https__Url`、`…__Certificate__Path`、`…__Certificate__KeyPath`），`deploy/k8s/components/api-tls` 是做好的 Kubernetes 版本：掛憑證 Secret、同一個埠改講 TLS 1.2 以上、探針改 HTTPS、管理介面改連 `https` 並以 `NODE_EXTRA_CA_CERTS` 信任簽發的 CA。啟用前建立 Secret `apikeymgmt-api-tls` 與 ConfigMap `apikeymgmt-api-ca`（鍵 `ca.crt`）。更新伺服器憑證不用重啟（Kestrel 重新載入檔案）；換 CA 時要重啟管理介面，`NODE_EXTRA_CA_CERTS` 只在啟動時讀取。

非 Development 環境只聽 http 時啟動記 Warning。流量由 service mesh 或加密的網路層保護時，設 `Security:InternalTrafficEncrypted=true` 關閉 API 的警告，管理介面同樣設 `NUXT_INTERNAL_TRAFFIC_ENCRYPTED=true`。

### 1.4 API 分類

| 分類 | 路徑前綴 | 用途 | 頻率 |
|:-----|:---------|:-----|:-----|
| Admin (Platform) | `/api/v1/admin/...` | 平台管理員操作（Tenant CRUD、Detection Rules） | 極低 |
| Tenant-Scoped | `/api/v1/tenants/{tenantId}/...` | 租戶內資源管理（Keys、Policies、Alerts、Audit） | 低～中 |
| Data Plane | `/api/internal/v1/...` | Gateway 金鑰驗證（叢集內部呼叫） | 極高 |

---

## 2. 共用規範

### 2.1 認證與授權

Control Plane（管理 API）帶 `Authorization: Bearer {JWT}`。

JWT Claims：

- `sub` — 使用者 ID（必填、非空白、不超過 200 字元，否則 401；兩種認證模式相同）
- `tenantId` — 所屬租戶（PlatformAdmin 不含此欄位）
- `role` — 角色
- `consumerId` — 所屬 Consumer（僅 Consumer 角色）
- `name` — 顯示名稱（選填；缺省以 `sub` 代，見 ADR-024）
- `iat` — 簽發時間。**人員權杖必填**，且不得早於 365 天前，否則 401（在驗證階段判定，不查資料庫；兩種認證模式相同）。只帶機器角色的權杖不受此限

**Token 驗證模式（二擇一，ADR-036）：**

| 模式 | 設定 | 驗證 |
|:-----|:-----|:-----|
| OIDC | `Jwt:Authority`、`Jwt:Audience` | 公鑰取自 discovery；issuer、audience、效期（`exp` 必填）、簽章全驗，只收 RS256／384／512、PS256／384／512、ES384、ES512，不收 ES256；以 P-256 金鑰簽章者，標頭寫什麼都不收 |
| 對稱金鑰 | `Jwt:SigningKey`；選填 `Jwt:Audience` | 只收 HS256，驗簽章與效期；不驗 issuer，有設 `Jwt:Audience` 才驗 audience（ADR-024，供開發與測試；非 Development 使用時啟動記 Warning） |

`Jwt:SigningKey` 與 `Jwt:Authority` 同時設定或都沒設定，服務拒絕啟動。

兩種模式都檢查權杖標頭的 `typ`（不分大小寫）：只收沒有 `typ`、`JWT`、`at+jwt`、`application/at+jwt`，其他值與非字串回 401。`Jwt:RequireAccessTokenType` 設為 `true` 時只收 `at+jwt`、`application/at+jwt`（預設 `false`；非布林值拒絕啟動）。

OIDC 模式另有：

- discovery 文件的 `issuer` 必須等於 `Jwt:Authority`（只容許結尾斜線差異），否則不採用其金鑰：尚未就緒（readiness 與帶權杖的請求回 503），並記一筆 Error。
- `Jwt:Claims:{Role,TenantId,ConsumerId}` 指定 IdP 使用的 claim 名稱（扁平名稱，不解析巢狀物件），預設同上；改名後原名稱的 claim 一律忽略。
- 角色 claim 可為陣列；本系統認得的角色（`PlatformAdmin`、`SecurityAdmin`、`TenantAdmin`、`Consumer`，以及下述機器角色 `KeyValidator`、`LeakReporter`、`KeyLocker`、`System`，區分大小寫）必須恰好一個。
- `sub` 必填；`tenantId`、`consumerId` 若出現必須是單一字串。
- 任一條件不符回 401。
- Gateway 等系統呼叫者以 client credentials 取得帶機器角色的 token；一種用途一個 client（見下「機器角色」）。

**AI 代理人的辨識（ADR-062）：**

AI 工具用自己的 OAuth client 取得人員的權杖。開關是 `Jwt:HumanClients`（人用的 client）：它與 `Jwt:AgentClients`（AI 的 client）都沒有設定時本功能關閉，行為不變。兩種認證模式相同。

| 項目 | 規則 |
|:-----|:-----|
| client 取自 | `client_id`，沒有時 `azp`。兩者不同、值不是字串或欄位重複回 401 |
| 比對 | 區分大小寫 |
| 啟動檢查 | 設了 `Jwt:AgentClients` 就必須有 `Jwt:HumanClients`，同一個 client 只能在其中一份；清單鍵的值是單一字串（含空字串與 JSON 空陣列）或含空白項目拒絕啟動 |
| `agent` claim | 只由本系統加上；權杖自帶的一律丟掉 |

啟用後，人員角色的權杖若 client 不在任一份清單回 401（含沒有任何 AI 清單時原本的 AI client）；只帶機器角色的權杖不受 `Jwt:HumanClients` 限制。

**AI 代理人能做什麼（ADR-062 §2、§3）：**

- 只能代表 `TenantAdmin` 與 `Consumer`，原有的租戶與 Consumer 限制照舊；混有其他角色的權杖也不行。
- 只能呼叫端點說明標示「AI 代理人：可呼叫」者：查詢 scope、金鑰政策、Consumer、金鑰、金鑰的存取策略，以及建立、輪替、暫停、恢復、撤銷金鑰。其他一律 403 `AGENT_NOT_ALLOWED`。
- 只能變更 `Sandbox` 金鑰（403 `AGENT_SANDBOX_ONLY`），建立與輪替只能是 `Signature` 金鑰（403 `AGENT_SIGNATURE_KEY_ONLY`）。兩者在確認金鑰存在與歸屬之後、檢查狀態之前判定，拒絕時不留任何資料。建立時省略 `credentialType` 者例外：實際類型要等 scope 檢查完才知道，所以在寫入資料前判定，可能先收到其他錯誤。
- 拒絕記安全事件 `ROLE_DENIED`，`reason` 是小寫的錯誤碼；衝著別的租戶被擋下時改記 `CROSS_TENANT_DENIED`（`tenant`）。事件帶 `agent`。
- 呼叫額度見 §2.8，稽核見 §3.5.1。

**角色與可存取範圍（概覽）：**

| 角色 | 說明 | 可存取範圍 |
|:-----|:-----|:-----------|
| PlatformAdmin | 平台超級管理員 | `/admin/*`、所有 `/tenants/*` |
| SecurityAdmin | 安全管理員 | 偵測規則、租戶列表、安全事件與告警、租戶的偵測警報與稽核、金鑰與 Consumer 的唯讀查詢、金鑰暫停／恢復／撤銷／解鎖 |
| TenantAdmin | 租戶管理員 | `/tenants/{own-tenantId}/*` |
| Consumer | API 消費者 | 自己 Consumer 的金鑰及其策略；團隊流程依 §3.6 |

**授權判定規則（ADR-033 §2）：**

1. 各端點可用的角色以 OpenAPI 端點說明的「可用角色」為準。
2. 路徑含 `{tenantId}` 時，除平台級角色（PlatformAdmin、SecurityAdmin）與過渡期的 `System` 外，任何角色的 `tenantId` claim 都必須相符，否則 403 `FORBIDDEN`。TenantId 取自 URL path 並與 JWT claims 交叉驗證，防止 IDOR。
3. Consumer 限自身：路徑含 `{consumerId}` 時比對 `consumerId` claim；路徑只有 `{keyId}` 時比對金鑰擁有者。缺少 claim 一律拒絕。

**機器角色（服務對服務）：**

| 角色 | 唯一可呼叫的端點 | 呼叫端 |
|:-----|:-----------------|:-------|
| `KeyValidator` | `POST /api/internal/v1/validate-key` | Gateway |
| `LeakReporter` | `POST /internal/security/leaked-keys` | 洩漏掃描工具 |
| `KeyLocker` | `POST /internal/keys/{keyId}/lock` | 外部偵測系統（內建偵測引擎在行程內鎖定，不經此端點） |

- 三者呼叫其他任何端點一律 403 `FORBIDDEN`。一個權杖只能有一個角色，所以同一個呼叫端不能在一個 client 上掛兩個。
- 機器角色的 Actor 型別是 `System`，`sub` 為服務名稱（ADR-024）。權杖僅解決「認證」；「僅限人為操作」類業務限制由 domain guard 以 Actor 型別拒絕（業務 Failure），不以 403 表達。
- 傳輸層的 mTLS 由部署環境提供。

**舊角色 `System`：** 等於上述三者相加，過渡期仍接受（另外保留一項行為：呼叫 §3.2.5 暫停端點得 422 `HUMAN_ACTOR_REQUIRED`，新角色得 403）。

| 項目 | 內容 |
|:-----|:-----|
| 設定 | `Jwt:AcceptLegacySystemRole`（環境變數 `Jwt__AcceptLegacySystemRole`），`true`／`false`，預設 `true`；其他值拒絕啟動 |
| `false` | 帶 `System` 的權杖一律 401，安全事件記 `TOKEN_REJECTED`／`invalid_claims` |
| `true` 時的可見性 | 指標 `apikeymgmt.auth.legacy_system_role`（從 0 起累加、不帶標籤）；每個副本對每個 `sub` 第一次出現時記一筆 Warning（最多 100 個 `sub`）；非 Development 啟動時記一筆 Warning |

### 2.2 Error Response

錯誤遵循 [RFC 9457 Problem Details](https://www.rfc-editor.org/rfc/rfc9457.html)，本文欄位見 OpenAPI 的 `Problem`。例外是 validate-key 的判定結果（§4.1）。

- `errorCode` 是穩定的識別碼，輸入驗證失敗帶完整子碼（`VALIDATION_ERROR:{子碼}`）；`type` 由它轉成小寫連字號。
- 沒有 `detail`，也沒有逐欄位的 `errors` 陣列。
- 部分錯誤另帶呼叫端處理所需的欄位（例如 `affectedKeys`），見各節。
- 各 BC 可擴展自訂 errorCode（如 `KEY_IN_TERMINAL_STATE`），HTTP Status 使用最接近語意的標準碼。

**共用錯誤碼：**

| errorCode | HTTP | 規則 |
|:----------|:-----|:-----|
| VALIDATION_ERROR | 400 | 輸入驗證失敗。查詢字串、游標或 request body 含 U+0000 亦同（所有端點一致） |
| UNAUTHORIZED | 401 | 認證失敗或缺少 Token。沒帶 Bearer token 時附 `WWW-Authenticate: Bearer realm="apikeymgmt"`；token 無效時附 `Bearer realm="apikeymgmt", error="invalid_token"`，不附原因 |
| TOKEN_REVOKED | 401 | 權杖已登出（§3.8.3），或使用者已被強制登出（§3.8.4）。附 `WWW-Authenticate: Bearer error="invalid_token"`，須取得新的權杖 |
| FORBIDDEN | 403 | 無權限。附 `WWW-Authenticate: Bearer error="insufficient_scope"` |
| NOT_FOUND | 404 | 資源不存在，或不屬於路徑指定的租戶 |
| CONFLICT | 409 | 同一資源的並行寫入衝突（樂觀並行、唯一鍵衝突）。呼叫端重讀後可重試（ADR-033 §3） |
| PAYLOAD_TOO_LARGE | 413 | request body 超過 1 MiB（所有端點一致；認證與授權先於本檢查，未認證回 401） |
| RATE_LIMITED | 429 | 超過管理 API 的每分鐘次數（§2.8）。請求未被處理，附 `Retry-After`（整數秒，至少 1） |
| INTERNAL_ERROR | 500 | 伺服器內部錯誤 |
| SERVICE_UNAVAILABLE | 503 | 見下。附 `Retry-After` |

503 的三種情形：

- OIDC 模式啟動後尚未取得 IdP 的簽章金鑰，無法驗證 Bearer token。
- validate-key 超過單一副本的同時處理上限（ADR-038 §3）。請求未被處理、nonce 未消耗，可用原請求重送。
- 資料庫暫時性錯誤。簽章請求重送後若回 `SIGNATURE_REPLAYED`，須重新簽章。

### 2.3 分頁

集合查詢用游標分頁，參數與回應外形見 OpenAPI。

- `pageSize` 預設 20、上限 100；`cursor` 首次查詢不傳。
- `nextCursor` 為 `null` 表示已到最後一頁。
- `totalCount` 是符合篩選條件的總筆數。安全事件查詢（§3.8.1）沒有這個欄位。

### 2.4 Common Headers

| Header | 方向 | 說明 |
|:-------|:-----|:-----|
| `Authorization` | Request | Bearer JWT |
| `Content-Type` | Both | `application/json` |
| `X-Request-Id` | Request | 選填的客戶端請求追蹤 ID（未提供則伺服器自動產生） |
| `X-Correlation-Id` | Both | 追蹤同一業務流程；請求值為合法 UUID 時沿用，否則伺服器每請求產生一個，回應一律帶回 |
| `Cache-Control` | Response | 所有回應（含錯誤與健康檢查）一律 `no-store` |

### 2.5 HTTP Status Code 慣例

建立成功 `201`；查詢、更新與狀態轉換成功 `200`；沒有回應本文 `204`；非同步任務已接受 `202`。

### 2.6 URL 命名慣例

路徑用 kebab-case、集合名詞用複數；JSON 屬性用 camelCase；時間與 Duration 用 ISO 8601。

### 2.7 欄位上限

超過上限回 `400`，不做截斷。字串長度以 UTF-16 code unit 計。其他欄位限制見 OpenAPI。

| 欄位 | 上限 | errorCode |
|:-----|:-----|:----------|
| `ipAllowlist` | 500 筆 | `VALIDATION_ERROR:ip_allowlist_too_many` |
| `scopes` | 100 筆 | `VALIDATION_ERROR:scopes_too_many` |
| `reason`（撤銷、暫停金鑰、鎖定、暫停租戶） | 1000 字元 | `VALIDATION_ERROR:reason_too_long` |
| `resolution` | 1000 字元（先去除前後空白） | `VALIDATION_ERROR:resolution_too_long` |
| `description`（Consumer） | 1000 字元 | `VALIDATION_ERROR:description_too_long` |
| `evidence`（鎖定） | 序列化後 16 KiB（UTF-8） | `VALIDATION_ERROR:evidence_too_large` |

### 2.8 管理 API 限速

每個副本各自計數（N 個副本的實際上限最多為 N 倍）。這不是 API 金鑰的限流（§3.3，由 Gateway 執行）。

預設值與範圍見[管理 API 限速](../operations.md#管理-api-限速adr-042)。

| `reason` | 對象 | 平台設定（§3.7） |
|:--|:--|:--|
| `user` | 每個登入者（權杖的 `sub`）的所有管理端點 | managementRequestsPerMinute |
| `heavy` | 每個登入者的較重操作；同時計入上一項 | heavyOperationsPerMinute |
| `anonymous` | 每個來源位址沒有權杖或權杖無效的請求 | anonymousRequestsPerMinute |
| `agent` | 每組「本人＋AI」的所有管理端點 | 設定檔 `ManagementRateLimit:AgentRequestsPerMinute`（預設 60） |
| `agent_heavy` | 每組「本人＋AI」的較重操作；同時計入上一項 | 設定檔 `ManagementRateLimit:AgentHeavyOperationsPerMinute`（預設 10） |

AI 代理人的請求只扣後兩項，不扣本人的（ADR-062 §5）。

- 登出（`DELETE /console/sessions`，§3.8.3）不計入 `user` 的額度，每個權杖另有同樣大小的一份，超過時 `reason` 仍記 `user`：持有權杖副本的人不能靠打空額度讓本人無法登出，包括本人之後重新登入的那一次。
- token bucket：容量為每分鐘次數，依同一速率連續補充。超過回 429 `RATE_LIMITED` 與 `Retry-After`。被 `heavy` 擋下的請求不計入 `user`。
- 較重操作：建立金鑰、輪替金鑰、申請稽核匯出、下載稽核匯出、註冊 Consumer、註冊團隊、登錄 scope、申請存取授權、強制登出使用者。
- 已登出或已強制登出的權杖不扣本人的額度：副本拒絕過一次之後記住它（只記 `header.payload` 的雜湊，到權杖到期為止，最多 10,000 筆），之後它的請求改扣來源位址的匿名額度（登出端點同樣）。只記「拒絕」，沒記住的照常查資料庫，不影響立即生效。
- 不限速：`/api/internal/*`、`/internal/*`、`/health/*`。其他請求都計入，含對不到任何端點的路徑。
- 來源位址：IPv6 以 /64 為一組；沒有來源位址的請求算同一組。管理介面或 Ingress 後方需設定 `ForwardedHeaders:KnownNetworks`，否則所有匿名請求共用代理的額度。
- 設定值每個副本快取 10 秒，改變後不必重啟；讀不到時沿用上次的值，從未讀到則用預設值。
- 被拒絕的請求記安全事件 `RATE_LIMITED`（不寫一般日誌）；帶了無效權杖而被限速的請求，另外照原因記 `TOKEN_REJECTED`，「偽造登入權杖」告警因此不受限速影響。指標 `apikeymgmt.management.rate_limited`（標籤 `kind`＝上表 `reason`）。
- 設定檔 `ManagementRateLimit:Enabled`（預設 `true`）可整個關閉；值不是 `true`／`false` 時拒絕啟動，非 Development 關閉時啟動記 Warning。

---

## 3. Control Plane APIs

### 3.1 Tenant Management

---

#### 3.1.1 POST /admin/tenants — 建立租戶

`CreateTenant`。名稱全平台不可重複，前後空白會去除。

#### 3.1.2 GET /admin/tenants/{tenantId} — 查詢租戶

`GetTenant`。

#### 3.1.2a GET /admin/tenants — 列出租戶

`ListTenants`。`name` 是不分大小寫的包含比對，`%`、`_` 視為一般字元。

#### 3.1.3 POST /admin/tenants/{tenantId}/suspend — 暫停租戶

`SuspendTenant`。只適用 `Active`。暫停後不能註冊 Consumer、團隊或建立、輪替金鑰；既有金鑰是否拒絕見 §3.7 `suspendedTenantBlocksKeys`。暫停不逐把改金鑰狀態。

#### 3.1.4 POST /admin/tenants/{tenantId}/reactivate — 重新啟用租戶

`ReactivateTenant`。只適用 `Suspended`。

#### 3.1.5 POST /tenants/{tenantId}/consumers — 註冊 Consumer

`RegisterConsumer`。名稱在租戶內不可重複。

#### 3.1.6 GET /tenants/{tenantId}/consumers — 查詢 Consumer 列表

`ListConsumers`。

#### 3.1.7 GET /tenants/{tenantId}/consumers/{consumerId} — 查詢單一 Consumer

`GetConsumer`。

#### 3.1.8 PUT /tenants/{tenantId}/consumers/{consumerId} — 更新 Consumer

`UpdateConsumer`。整份取代。

---

### 3.2 Key Lifecycle

> 鎖定走內部端點（§3.2.10）；到期與寬限期結束由背景工作處理，沒有端點。`Locked` 的金鑰到期轉為 `Revoked`，其他轉為 `Expired`。

---

#### 3.2.1 POST /tenants/{tenantId}/consumers/{consumerId}/keys — 建立 API 金鑰

`CreateApiKey`。欄位與錯誤碼見 OpenAPI。

**金鑰內容**

- `rawKey` 只在建立與輪替的回應出現一次。任何查詢回應都不含金鑰雜湊或明文。
- `truncatedKey` 是 `...` 加金鑰末四碼（屬 checksum）；沒有末四碼的舊金鑰回 `null`。

**上限**

- 每個 Consumer 每個環境最多 10 把啟用中的金鑰（`KEY_LIMIT_EXCEEDED`）。上限只擋新建，不擋恢復與解鎖。
- 名稱在同一 Consumer 與環境內不可重複。
- 效期上限依環境（§3.7）。

**簽章金鑰（ADR-037）**

- `credentialType` 建立後不可變。省略時：任一 scope 需要簽章則為 `Signature`，否則 `Bearer`。
- `publicKey` 只收 P-384 SPKI PEM 的未壓縮點編碼。壓縮點、顯式參數、私鑰、憑證、其他曲線（含 P-256）一律拒絕。回應與日誌不含輸入內容。
- thumbprint（RFC 7638，base64url）由解析後的座標計算，與輸入文字無關。`algorithm` 為 `ecdsa-p384-sha384`。
- `Signature` 金鑰沒有 `rawKey`（欄位省略，不是 `null`），`keyPrefix`、`truncatedKey` 為 `null`。`Bearer` 金鑰的建立與輪替回應沒有 `algorithm`、`publicKeyThumbprint`。
- 同一租戶登記過的公鑰（含已撤銷的金鑰）不能再用（`PUBLIC_KEY_ALREADY_REGISTERED`）。其他租戶的登記不影響，也不透露。

#### 3.2.2 GET /tenants/{tenantId}/consumers/{consumerId}/keys — 查詢 Consumer 的金鑰列表

`ListConsumerKeys`。列表不回傳 `policyId`、`successorKeyId` 等詳細欄位，要查單一金鑰。

`suspendedBySecurity` 只在 `Suspended` 時可能為 `true`（§3.2.5；§3.2.2a、§3.2.3 同）。

#### 3.2.2a GET /tenants/{tenantId}/keys — 跨 Consumer 搜尋金鑰

`SearchKeys`。`name` 是不分大小寫的包含比對，`%`、`_` 視為一般字元。`unusedSince` 比對 `lastUsedAt`，從未使用者比對 `createdAt`。

#### 3.2.3 GET /tenants/{tenantId}/keys/{keyId} — 查詢單一金鑰詳情

`GetKey`。`successorKeyId`、`predecessorKeyId`、`graceDeadline` 只在輪替相關狀態有值。

---

#### 3.2.4 POST /tenants/{tenantId}/keys/{keyId}/rotate — 輪替金鑰

`RotateKey`。欄位與錯誤碼見 OpenAPI。

- 只能輪替 `Active` 且未到期的金鑰。同一 Consumer 與環境同時只能有一把 `Rotating`。
- **新金鑰沿用原金鑰的 `expiresAt`，輪替不會延長效期。** 快到期時建立新金鑰（§3.2.1），換用後再撤銷舊的，步驟見 [SOP-13 步驟 8](../sop/sop-13-api-consumer-onboarding.md)。
- 新金鑰的 IP 白名單與速率限制複製自原金鑰。
- `gracePeriod` 預設 24 小時，上限為平台設定 `maxGracePeriodDays`（§3.7）。
- `grantId` 省略時沿用原金鑰的授權（§3.6）。原金鑰持有的 scope 已停用時不能輪替。
- `Signature` 金鑰必附新的公鑰，不得沿用舊公鑰。持有需簽章 scope 的 `Bearer` 金鑰不能輪替，須另建 `Signature` 金鑰。

---

#### 3.2.5 POST /tenants/{tenantId}/keys/{keyId}/suspend — 暫停金鑰

`SuspendKey`。只適用 `Active`、`Rotating`（資安接手除外，見下）。僅限人為操作。

輪替中的金鑰也可暫停：暫停期間驗證一律失敗，`graceDeadline` 不變，到期仍完成輪替（撤銷），同 Consumer + Environment 仍不能開始另一次輪替。恢復時回到 `Rotating`。

**暫停分級：** 操作者為 SecurityAdmin 或 PlatformAdmin 時，這次暫停屬資安層級（`suspendedBySecurity: true`），TenantAdmin 不能恢復。資安層級可以對「由租戶暫停」的金鑰再下一次暫停，接手為資安暫停（否則租戶管理員搶先自行暫停即可避開）；已是資安暫停、或操作者為 TenantAdmin 時回 `INVALID_STATE_TRANSITION`。`KeySuspended` 事件帶 `bySecurity`，稽核記錄的 after 為 `suspendedBySecurity`。恢復、撤銷、到期時清除。TenantAdmin 仍可撤銷資安暫停的金鑰。

**一併暫停輪替的另一把（`includeRotationPair: true`）：** 指定的是舊金鑰時，另一把是 `successorKeyId`；指定的是新金鑰時，另一把是 `predecessorKeyId`，且僅限該舊金鑰的輪替仍在進行（其 `successorKeyId` 指向本金鑰）。另一把套用相同的理由、操作者與暫停層級，各自產生一筆 `KeySuspended` 事件與稽核記錄；不能暫停者（終態、`Locked`、已是資安暫停等）略過，不算失敗。兩把在同一次存檔，任一把有並行衝突則整個請求回 409 `CONFLICT`。回應的 `pairedKeyId` 是實際一併暫停的另一把，沒有則為 `null`。指定金鑰本身的檢查與錯誤碼不變。恢復不連動，仍逐把恢復。

#### 3.2.6 POST /tenants/{tenantId}/keys/{keyId}/resume — 恢復金鑰

`ResumeKey`。只適用 `Suspended`。資安層級的暫停只有 SecurityAdmin、PlatformAdmin 能恢復（`RESUME_REQUIRES_SECURITY_ADMIN`）；狀態檢查先於本項。

#### 3.2.7 POST /tenants/{tenantId}/keys/{keyId}/unlock — 解鎖金鑰

`UnlockKey`。只適用 `Locked`。`Locked` 只由系統偵測觸發，解鎖是人工確認安全後的操作。

#### 3.2.8 POST /tenants/{tenantId}/keys/{keyId}/revoke — 撤銷金鑰

`RevokeKey`。任何非終態（`Active`、`Rotating`、`Locked`、`Suspended`）都可撤銷，不能復原。

---

#### 3.2.9 POST /internal/security/leaked-keys — Secret Scanner 批次撤銷洩漏金鑰

`RevokeLeakedKeys`。內部端點，不對外暴露；mTLS／Internal Service Token 依 ADR-024 後置。欄位與錯誤碼見 OpenAPI。

**金鑰格式**

- 完整金鑰為 `{prefix}_{40 個十六進位字元}_{4 碼校驗}`（隨機段 160 bits）。
- prefix 為 `apk_{租戶段}_{環境}`。租戶段取 tenantId 去除非英數字、轉小寫後的前 12 碼（不足則全取）；舊金鑰的 4 碼租戶段照常可用。
- 掃描用正規式：`apk_[a-z0-9]{0,12}_[a-z]{1,4}_[0-9a-f]{40}_[0-9a-f]{4}`。
- 隨機段為 32 字元的舊格式不支援，一律 `KEY_FORMAT_INVALID`，需重新建立金鑰。

**撤銷規則**

- 通報不帶 `tenantId`（全域掃描，通報時不知租戶）。
- 有 `apiKey` 時忽略 `prefix`，以雜湊精確撤銷那一把。`apiKey` 不寫入日誌、事件與回應。
- 對符合的非終態金鑰逐把套用 §3.2.8 的撤銷語意（reason 固定為 `"Key leaked in public repository"`），並發 `KeyLeakNotificationRequested` 通知（受眾：Security Admin、Consumer）。沒有符合的回空陣列。
- 以 prefix 比對且該 prefix 的金鑰（含已撤銷、已過期者）分屬超過一個租戶時，一把都不撤銷，並以 Critical 等級通知 Security Admin；需以 `apiKey` 重送或人工處理。

#### 3.2.10 POST /internal/keys/{keyId}/lock — Monitoring 異常偵測自動鎖定金鑰

`LockKey`。給外部偵測系統的內部端點，不對外暴露；mTLS／Internal Service Token 依 ADR-024 後置。欄位與錯誤碼見 OpenAPI。

- 輸入驗證在查詢金鑰之前。`tenantId` 與 `keyId` 一起定位金鑰（租戶隔離）。
- 只能鎖定 `Active`。`Rotating` 回 `KEY_ROTATING`：不鎖定、狀態不變，舊金鑰在寬限期內仍有效，需人工撤銷。
- `severity`、`detectedAt` 原樣透傳，不驗證嚴重度。`evidence` 自由形狀，原樣進 `KeyLocked` 事件。

#### 3.2.11 GET /scopes — 列出可指派的 scope

`ListScopes`。只列已核可（`Approved`）者，依名稱排序（ordinal），不分頁。TenantAdmin、Consumer 只看得到無擁有者的與自己租戶團隊擁有的；PlatformAdmin、SecurityAdmin 看全部。

#### 3.2.12 金鑰通知（背景工作）

每小時一輪（`BackgroundJobs:KeyNoticeInterval`），同一時間只有一個副本執行。走既有通知管道；送出失敗的下一輪再試（可能重送，不會漏送），送達後記在資料庫，重啟或換副本不重送。通知只含金鑰名稱、`keyId`、Consumer 與日期，不含金鑰內容。

沒有能送到人的通知管道（未設 `Notifications:WebhookUrl`）時，本節的通知與自動暫停整輪不執行，也不記任何「已通知」；只偵測遙測中斷。設定之後照常通知，自動暫停的 14 天從通知真正送達起算。

**即將到期**（平台設定 `keyExpiryNoticeDays`＝N，0 關閉）

- 對象：未終結（不是 `Revoked`、`Expired`）且沒有後繼金鑰、尚未過期的金鑰。
- 到期前 N 天通知一次；N 大於 7 時，到期前 7 天再通知一次。第一次發現時已不足 7 天的只通知一次。
- 每個租戶每輪合併成一則：`tenantId` 為該租戶，`data` 含 `type`＝`KEY_EXPIRING`、`severity`、`keyCount`、`recipientRole`＝`TenantAdmin`；內文列出最多 20 把（依到期日近者優先）。每輪全平台最多處理 1,000 把，其餘下一輪。

**久未使用**（`unusedKeyNoticeDays`＝D，0 關閉，同時也不自動暫停）

- 對象：`Active` 且所屬租戶不是暫停中的金鑰。最後使用時間（從未用過算建立時間）與最近一次恢復（resume、unlock）都在 D 天以前。
- 每次閒置只通知一次；之後有使用或被恢復，重新起算。`data.type`＝`KEY_UNUSED`，合併方式與清單上限同上。
- `suspendUnusedKeys` 為 true 時，通知送達 14 天後仍未使用就由系統暫停：一般層級（`suspendedBySecurity`＝false，TenantAdmin 可恢復），稽核 `KEY_SUSPENDED` 的執行者為系統並附原因。只有內文已預告會自動暫停的通知才起算 14 天：開關打開後，先前只收到一般通知的金鑰會再收到一次有預告的通知，從那次起算。
- 過去 24 小時全平台沒有任何使用紀錄更新時（多半是遙測中斷），該輪不暫停並記 Warning。
- 中斷結束後 14 天內也不暫停。每一輪都偵測並保存最近一次中斷（不論開關與有沒有待暫停的金鑰，跨副本與重啟有效）：使用紀錄靜默超過 24 小時，或本工作距上一輪超過 24 小時（整個服務停機）。從來沒有任何使用紀錄的環境不記中斷。
- 暫停後通知該租戶，`data.type`＝`KEY_SUSPENDED_UNUSED`、`severity`＝`High`，合併方式同上，內文說明原因與如何恢復。通知失敗不影響暫停，下一輪再送；送出前已恢復的不通知。

#### 3.2.13 GET /admin/pepper-usage — 還有多少金鑰停在舊的 pepper

`GetPepperUsage`。

金鑰雜湊用的 pepper 可以更換：`ApiKeyHashing:Pepper` 是目前的，`ApiKeyHashing:PreviousPepper`（選填）是上一個。新金鑰一律用目前的；驗證與洩漏通報先用目前的查，查不到且設有上一個才再查一次（該期間無效金鑰與舊金鑰各多一次查詢）。沒有原文就算不出新雜湊，舊金鑰不會自動轉換：持有者要輪替或重新建立金鑰，之後才能移除 `PreviousPepper`。移除後仍停在舊 pepper 的金鑰一律回 `KEY_NOT_FOUND`。

只計算仍可使用（未撤銷、未到期）的 Bearer 金鑰；簽章金鑰不使用 pepper。`keysNotOnCurrentPepper` 為 0 即可移除上一個 pepper。

---

### 3.3 Access Policy

> 每把金鑰有自己的存取策略，在建立金鑰的同一交易內建立，沒有建立端點；以 `keyId` 定位（1:1）。scope 屬於金鑰，不屬於策略。

---

#### 3.3.1 GET /tenants/{tenantId}/keys/{keyId}/policy — 查詢金鑰的存取策略

`GetKeyAccessPolicy`。

- `ipAllowlist` 為空陣列表示不限制來源 IP（預設開放）。
- 建立金鑰時套用的預設限流：`quotaLimit` 10000、`quotaPeriod` `PT1H`、`rateLimit` 100、`burstLimit` 150。

#### 3.3.2 PUT /tenants/{tenantId}/keys/{keyId}/policy/ip-allowlist — 更新 IP 白名單

`UpdateKeyIpAllowlist`。整份取代。

- 不收 IPv4-mapped IPv6、`0.0.0.0/0`、`::/0`。
- 已撤銷或到期的金鑰不能改（§3.3.3 同）。

#### 3.3.3 PUT /tenants/{tenantId}/keys/{keyId}/policy/rate-limit — 更新速率限制

`UpdateKeyRateLimit`。整份取代。限流由 Gateway 執行。

---

### 3.4 Monitoring & Detection

> **混合作用域**：DetectionRule 是平台級 Global 資源（`/admin/`）；SecurityAlert 屬於租戶。

---

#### 3.4.1 POST /admin/detection-rules — 建立偵測規則

`CreateDetectionRule`。欄位與錯誤碼見 OpenAPI。

**怎麼判讀：**

- `AUTH_FAILURE_RATE` 的門檻是百分比（0–100）；窗口內少於 10 筆嘗試時不判斷。
- 基線只能搭配 `REQUEST_RATE`。基線每小時計算一次，取最近 7 天的每分鐘請求數（沒有流量算 0，鎖定期間不計）。金鑰未滿 7 天，或基線為 0 時，基線規則不觸發。

#### 3.4.2 GET /admin/detection-rules — 查詢偵測規則列表

`ListDetectionRules`。

#### 3.4.3 PUT /admin/detection-rules/{ruleId} — 更新偵測規則

`UpdateDetectionRule`。部分更新，至少一項；`condition` 整體取代，`name` 不可改。

#### 3.4.4 POST /admin/detection-rules/{ruleId}/toggle — 啟用/停用規則

`ToggleDetectionRule`。

#### 3.4.5 GET /tenants/{tenantId}/alerts — 查詢安全警報列表

`ListAlerts`。

#### 3.4.6 POST /tenants/{tenantId}/alerts/{alertId}/acknowledge — 確認警報

`AcknowledgeAlert`。只適用 `Open`。

#### 3.4.7 POST /tenants/{tenantId}/alerts/{alertId}/resolve — 解決警報

`ResolveAlert`。`Open` 與 `Acknowledged` 可以結案。

### 3.5 Audit & Compliance

> 稽核只由事件訂閱寫入，對外只提供查詢與匯出。保存期限與清除見 §3.7。

---

#### 3.5.1 GET /tenants/{tenantId}/audit-logs — 搜尋審計日誌

`SearchAuditLogs`。`actor` 是執行者 ID。由 AI 代理人代為操作時，回應的 `actor` 另有 `agent`（AI 的 client），CSV 匯出在最後一欄 `actorAgent`（ADR-062）。`resourceType` 是資源的型別名稱，例如 `ApiKey`、`AccessPolicy`、`SecurityAlert`、`Team`、`AccessGrant`、`Scope`、`User`。

#### 3.5.2 POST /tenants/{tenantId}/audit-logs/export — 批次匯出審計日誌

`RequestAuditExport`。非同步任務，完成後透過通知系統提供下載連結。

每租戶同時最多 3 個 `Processing` 工作（`EXPORT_LIMIT_EXCEEDED`）。背景處理每輪各租戶先各處理一筆，再處理下一筆。

#### 3.5.3 GET /tenants/{tenantId}/audit-logs/exports/{exportId} — 取得匯出結果

`GetAuditExport`。檔案格式見 OpenAPI。

- 同一工作連續失敗 3 次，或超過單次上限 100,000 筆時狀態為 `Failed`。
- 匯出內容保留 7 天，之後由清理工作刪除，狀態為 `Expired`。
- CSV 的值一律加引號、內含引號以兩個引號跳脫；以 `=`、`+`、`-`、`@`、Tab、CR 開頭的值前置單引號，避免試算表當公式執行。
- 匯出不存在或屬於其他租戶時回 404。

---

### 3.6 Team Access

> 裁決依據 ADR-027、ADR-035。租戶端點的路徑以 `/api/v1/tenants/{tenantId}` 為前綴。

「團隊管理者」＝操作者的 `sub` 在該團隊名單內，由 Handler 判定；不符回 403 `FORBIDDEN`。PlatformAdmin 能執行團隊流程的每一步，需要團隊管理者身分的步驟仍要在名單內（收回授權除外）。

| 端點（`operationId`） | 追加條件 |
|:--|:--|
| `RegisterTeam`、`ChangeTeamAdmins` | 租戶或平台管理員 |
| `ListTeams`、`GetTeam` | 欄位依可見性 |
| `RegisterScope` | 該團隊管理者 |
| `ListTeamScopes` | — |
| `RequestAccess` | `teamId` 是使用方，限其管理者 |
| `ListAccessGrants`、`GetAccessGrant` | 依可見性 |
| `ApproveAccessGrant`、`RejectAccessGrant`、`ApproveAccessGrantAmendment`、`RejectAccessGrantAmendment` | 提供方團隊管理者 |
| `AmendAccessGrant` | 使用方團隊管理者 |
| `RevokeAccessGrant` | 提供方團隊管理者、SecurityAdmin 或 PlatformAdmin |

平台端點（不在租戶前綴下）：`ListScopeRegistrations`、`ApproveScope`、`RejectScope`、`AssignScopeOwner`、`SetScopeSignatureRequirement`。

#### 誰看得到什麼

| 資料 | 看得到的人 |
|:--|:--|
| 團隊的 id 與名稱、scope 清單 | 同租戶任何角色、PlatformAdmin、SecurityAdmin |
| 團隊的 `consumerId` | 該團隊管理者與所屬 Consumer、TenantAdmin、PlatformAdmin、SecurityAdmin |
| 團隊的 `adminSubjects` | 該團隊管理者、TenantAdmin、PlatformAdmin、SecurityAdmin |
| 授權 | TenantAdmin、PlatformAdmin、SecurityAdmin 看全部；其他人只看得到自己管理或所屬 Consumer 的團隊相關者 |

看不到的欄位為 `null`。

#### 團隊與授權

- 一個團隊對應一個 Consumer，一個 Consumer 只能屬於一個團隊（`TEAM_CONSUMER_ALREADY_LINKED`）。團隊名稱在租戶內不可重複。
- `adminSubjects` 每項 1–200 字，重複值只留一筆。
- 不能向自己的團隊申請授權。申請與核准的 scope 必須是提供方已核可的（`SCOPE_NOT_OWNED_BY_PROVIDER`）。
- 同一對團隊只能有一筆待審或生效的授權（`ACCESS_GRANT_ALREADY_EXISTS`）。
- 授權沒有到期日。變更待審期間原內容繼續有效。
- 收回授權與金鑰的其他寫入相撞時，系統重試 3 次，仍失敗回 409 `CONFLICT`，呼叫端重送即可。

#### scope 的核可與歸屬

- 團隊登錄的 scope 是 `Pending`，核可前不可用於金鑰（`SCOPE_NOT_FOUND`）與授權（`SCOPE_NOT_OWNED_BY_PROVIDER`），不出現在 `GET /api/v1/scopes`。每個租戶最多 50 個待核可（`SCOPE_PENDING_LIMIT_EXCEEDED`）。
- approve 適用 `Pending`、`Disabled`；reject 只適用 `Pending`，刪除該列，名稱可再註冊。
- approve 的 body 可省略或帶 `{ "requiresSignature": false }`。`Pending` 省略即需要簽章（ADR-037 §2）；`Disabled` 省略則沿用原設定。
- 收回擁有權（`teamId: null`）使 scope 成為 `Disabled`、無擁有者：不能用於新建或輪替金鑰（`SCOPE_NOT_FOUND`），不出現在 `GET /api/v1/scopes`；既有金鑰仍可驗證。`Disabled` 可再指派團隊（回 `Approved`），或由 PlatformAdmin 以 approve 開放給所有租戶（`Approved`、無擁有者）。設定檔同步不改變它。
- 變更擁有者：`Pending` scope 回 `INVALID_STATE_TRANSITION`；指定目前的擁有者為無操作；對無主且 `Approved` 的 scope 帶 `teamId: null` 即停用它。
- 轉移或收回時仍有 Active 授權包含該 scope，回 `SCOPE_IN_ACTIVE_GRANT`（`force` 不能略過，須先修改或收回授權）。
- 會使非終態金鑰無法照原樣輪替時（收回時有金鑰持有它；指派或轉移會影響其他租戶、或同租戶其他 Consumer 的金鑰），未帶 `force: true` 回 `SCOPE_IN_USE`，problem 另含 `affectedKeys`、`affectedTenants`（只有數量）。
- 簽章要求適用 `Approved`、`Disabled`。開啟時有非終態 `Bearer` 金鑰持有該 scope 且未帶 `force`，回 409 `SCOPE_IN_USE`，同樣附 `affectedKeys`、`affectedTenants`。
- scope 登錄清單依名稱遞增分頁。無主者三個 `owner*` 欄位為 `null`；設定檔登錄與升級前的列 `createdAt` 為 `null`。

**稽核**

- 動作 `SCOPE_APPROVED`、`SCOPE_REJECTED`、`SCOPE_OWNER_CHANGED`、`SCOPE_SIGNATURE_REQUIREMENT_CHANGED`（resourceType `Scope`）。
- 事件歸屬擁有團隊的租戶；收回為無主時歸原擁有者的租戶；無擁有者的 scope 記在保留租戶 `platform`。
- `SCOPE_APPROVED` 的 after 含 `requiresSignature`。`Disabled` 的重新開放同樣記 `SCOPE_APPROVED`（before 為 `Disabled`，租戶 `platform`）。停用無主的 scope 記 `SCOPE_DISABLED`（租戶 `platform`）。

#### 金鑰端點的變動

- 建立與輪替金鑰可帶 `grantId`；輪替未給時沿用原金鑰的。
- 金鑰要求的 scope 只要有一個屬於別的團隊，就必須帶 `grantId`，且所有 scope 都在該授權內（否則 `SCOPE_NOT_GRANTED`）。
- 授權不存在或不屬於該 Consumer 回 `GRANT_NOT_FOUND`；未生效或已收回回 `GRANT_NOT_ACTIVE`。
- 改授權範圍不回寫既有金鑰：金鑰的權限在建立時固定。
- 收回授權只撤銷掛著該 `grantId` 的金鑰；沒有 `grantId` 的存量金鑰（例如 scope 指派擁有者之前發出的）不受影響，仍可通過驗證，下次輪替時才依當下規則檢查。查詢方式見[維運手冊](../operations.md)「資安處置：收回授權」。

---

### 3.7 平台設定

`GetPlatformSettings`、`UpdatePlatformSettings`。欄位與範圍見 OpenAPI，預設值見[平台設定](../operations.md#平台設定)。

| 欄位 | OpenAPI 之外的效果 |
|:--|:--|
| maxGracePeriodDays | 不影響已在輪替中的金鑰（§3.2.4） |
| suspendedTenantBlocksKeys | 為 true 時暫停中租戶的金鑰驗證失敗（§4.1 `TENANT_SUSPENDED`） |
| securityEventRetentionDays | 已結案的告警與已過期或失敗的稽核匯出工作沿用同一天數 |
| auditRetentionDays | 到期永久刪除（見下） |
| maxKeyValidityDays* | 不影響既有金鑰與輪替（新金鑰沿用原到期日） |
| suspendUnusedKeys | 通知後 14 天仍沒用就自動暫停（§3.2.12） |

限速三項見 §2.8；通知兩項見 §3.2.12。

- PUT 整份取代。`version` 不是目前值回 409 `CONFLICT`；尚未儲存過時為 `"0"`。
- 值沒有改變時不寫入、不產生稽核。變更產生稽核 `PLATFORM_SETTINGS_CHANGED`（租戶 `platform`，before／after 為各設定值）。

**縮短稽核保存期限**

- body 要多帶 `"confirmAuditDeletion": true`（其他情況忽略此欄）。沒帶就回 409 `AUDIT_RETENTION_SHORTENED`、什麼都不改，並附 `affectedAuditEntries`（早於新期限的稽核筆數，最多數到 100000）與 `affectedAuditEntriesCapped`。
- 成功後另發通知（`tenantId`＝`platform`，`data.type`＝`AUDIT_RETENTION_SHORTENED`、`severity`＝`High`，含 `previousDays`、`newDays`、`changedBy`、`estimatedDeletions`（超過 100,000 為 `100000+`））；送不出去不影響設定。

**清除**

- 到期的稽核由每日的資料保留工作分批刪除，截止時間取整到 UTC 日。每個截止時間有刪除時產生一筆 `AUDIT_PURGED`（租戶 `platform`，resourceType `AuditEntry`，actor 為 `System`，after 為 `cutoff` 與 `count`）。
- 資料庫端只允許經由 `purge_audit_entries` 刪除至少 365 天前的紀錄。
- 保存清理工作另檢查清除紀錄（`AUDIT_PURGED`）：截止時間超過目前保存期限允許的範圍（最近一次改動期限之後）時記 Error，並以 `AUDIT_PURGE_OUTSIDE_RETENTION`（`Critical`）通知一次。

#### GET /api/v1/key-policy — 建立金鑰時的限制

`GetKeyPolicy`。供沒有權限讀平台設定的角色在建立金鑰前顯示效期上限；不含其他設定。

---

### 3.8 安全事件

> 認證、授權與金鑰驗證的拒絕，跨租戶存取，以及管理介面登入。與 §3.5 稽核日誌分開：量大、可清除、依保留天數刪除。重複出現時的告警見 §3.9。

#### 3.8.1 GET /admin/security-events — 查詢安全事件

`SearchSecurityEvents`。新到舊，分頁沒有 `totalCount`。`tenantId` 比對 `tenantId` 或 `targetTenantId`；`from`、`to` 比對 `firstSeenAt`。

| type | reason | 記錄時機 |
|:-----|:-------|:---------|
| `TOKEN_REJECTED` | `missing`、`expired`、`invalid_signature`、`invalid_claims`、`invalid`、`login_*`（§3.8.2）、`revoked`（§3.8.3）、`signed_out`（§3.8.4）、`unknown_client`（§2.1） | 401。無效 token 內的 `sub` 未經驗證，不記為 `subject`；`revoked`、`signed_out` 的權杖驗證過，帶 `subject`。`unknown_client` 的簽章是對的，不計入 `TOKEN_FORGERY` |
| `ROLE_DENIED` | —；AI 代理人被拒時是 `agent_not_allowed`、`agent_sandbox_only`、`agent_signature_key_only` | 角色不足的 403，以及對 AI 代理人的拒絕（ADR-062）。使用者帶 `tenantId` 而路由指向別的租戶時改記 `CROSS_TENANT_DENIED`（`tenant`），同一請求只記一筆 |
| `CROSS_TENANT_DENIED` | `tenant`、`consumer` | 跨租戶或跨 consumer 的 403 |
| `CROSS_TENANT_ACCESS` | — | PlatformAdmin、SecurityAdmin 存取 `/tenants/{tenantId}/…` |
| `API_KEY_REJECTED` | validate-key 的 errorCode | 已識別的金鑰帶 `keyId`、`tenantId`；`sourceIp` 取請求內容，以標準寫法記錄（IPv4-mapped IPv6 轉 IPv4、去掉 zone），不是 IP 位址的記為空 |
| `SIGNATURE_REJECTED` | `malformed`、`authority_not_allowed`、`unknown_key`、`outside_window`、`bad_signature` | 簽章驗過前的拒絕，不帶 `keyId` |
| `CONSOLE_LOGIN_SUCCEEDED` | — | §3.8.2 |
| `CONSOLE_LOGOUT` | — | §3.8.3 |
| `AUDIT_ACCESSED` | `audit`、`export`、`security_events` | 成功讀取審計日誌（§3.5.1）、取得匯出檔（§3.5.3，只查進度不記）、讀取安全事件。帶 `subject`；讀的是別的租戶時帶 `targetTenantId`。不計入任何告警 |
| `RATE_LIMITED` | `user`、`heavy`、`anonymous`、`agent`、`agent_heavy` | 429（§2.8）。帶 `sourceIp`（`anonymous` 的 IPv6 為所屬 /64 的起始位址）、已驗證的 `subject`、`route`（對不到端點時為空） |

- 來自 AI 代理人的事件另帶 `agent`（AI 的 client），只取自驗證過的權杖；本人操作與舊紀錄為 null。
- 同一分鐘內 `type`、`reason`、`sourceIp`、`subject`、`tenantId`、`targetTenantId`、`keyId`、`method`、`route`、`agent` 相同者合併為一列累加 `count`。
- 每個副本每分鐘每種 `type` 最多 500 個不同組合（已識別金鑰或已驗證使用者的事件另計 500），其餘併入 `reason`＝`overflow`、來源欄位為空的一列。
- `route` 是路由樣式；不記 token、金鑰、雜湊與請求內容。
- 寫入為背景批次（每秒），高負載時可能丟棄（指標 `apikeymgmt.security_events.dropped`）。
- 保留天數由平台設定 `securityEventRetentionDays` 決定。

#### 3.8.2 POST /console/sessions — 記錄管理介面登入

`RecordConsoleLogin`。管理介面登入時以使用者的 token 呼叫：成功記 `CONSOLE_LOGIN_SUCCEEDED`；token 無效走一般 401，記 `TOKEN_REJECTED`，`route` 即可看出是登入。

沒有 token 可送的登入失敗，不帶 `Authorization`、改帶 `X-Console-Login-Failure`，記為 `login_<值>`；清單外的值忽略。兩者可並存：管理介面自己拒絕的 token 帶 `rejected`，即使本 API 接受它也記為 `TOKEN_REJECTED`，不記成登入成功。

#### 3.8.3 DELETE /console/sessions — 登出

`EndConsoleSession`。記 `CONSOLE_LOGOUT`。

- 本次請求的權杖從此不能用於任何管理端點（含再次登出與 §3.8.2），所有副本立即生效：回 `401 TOKEN_REVOKED`，記 `TOKEN_REJECTED`／`revoked`（不計入 `TOKEN_FORGERY`）。同一使用者的其他權杖不受影響。並行的多次登出各回 `204` 或 `401 TOKEN_REVOKED`。
- 只保存權杖 `header.payload` 的 SHA-256，不存權杖；簽章段改寫法不能繞過。保留到權杖的 `exp` 加時鐘容許值之後由背景工作刪除。
- 人為角色打到管理端點的每個請求查一次資料庫，不快取；查不到資料庫時請求失敗（`503`），不放行。查詢在限速之後，被限速的請求不查。機器角色不查；對稱金鑰模式下兼有人為與機器角色的權杖，打內部端點時也會查，登出後同樣回 `401 TOKEN_REVOKED`。

#### 3.8.4 POST /admin/users/sign-out — 強制登出

`SignOutUser`。`subject` 是權杖的 `sub`，逐字比對、區分大小寫。

- 該 `subject` 的人員權杖只要 `iat` 不晚於 `revokedBefore` 加 60 秒（容許 IdP 時鐘較快），在所有副本立即失效：回 `401 TOKEN_REVOKED`，記 `TOKEN_REJECTED`／`signed_out`。人員權杖一定要有 `iat`（§2.1），所以沒有無從判定的情形。
- 因此強制登出後 **60 秒內重新登入仍會被拒**，請稍後再登入。
- **對系統帳號無效**：機器角色的權杖不查這份紀錄（驗證熱路徑不增加查詢）。系統帳號外洩請在 IdP 停用或更換其憑證。
- 只讓既有權杖失效，不停用帳號；帳號仍能向 IdP 取得新權杖，需要時在 IdP 停用。
- 可重複呼叫；`revokedBefore` 只會往後。每次呼叫產生一筆稽核 `USER_SIGNED_OUT`（租戶 `platform`，resourceType `User`，resourceId 為 `subject`，after 為 `revokedBefore`，含原因）。
- 紀錄在 `revokedBefore` 之後保留 365 天（另加 2 分鐘容許值）；簽發超過 365 天的人員權杖本來就不被接受（§2.1），紀錄刪除後不會復活。與 §3.8.3 的名單在同一次資料庫往返查詢，不快取。

---

### 3.9 安全事件告警

> 把 §3.8 的安全事件彙總成平台層級的告警並通知。與 §3.4 的偵測警報（依租戶、依金鑰用量）分開。

#### 3.9.1 告警類型

預設門檻與時間範圍見[安全事件告警](../operations.md#安全事件告警)。

| type | 名稱 | 計入的安全事件 | 分組（`targetKind`） | 嚴重度 |
|:-----|:-----|:---------------|:---------------------|:-------|
| `KEY_GUESSING` | 猜測金鑰 | `API_KEY_REJECTED`，reason 為 `KEY_NOT_FOUND`、`KEY_FORMAT_INVALID`、`overflow` | `SourceIp` | High |
| `TOKEN_FORGERY` | 偽造登入權杖 | `TOKEN_REJECTED`，reason 為 `invalid_signature`、`invalid_claims`、`invalid`、`overflow` | `SourceIp` | High |
| `CROSS_TENANT_ATTEMPT` | 嘗試跨租戶存取 | `CROSS_TENANT_DENIED`，reason 為 `tenant`、`overflow` | `Subject` | High |
| `REVOKED_KEY_USED` | 使用已撤銷的金鑰 | `API_KEY_REJECTED`，reason 為 `KEY_REVOKED` | `Key` | Medium |
| `REVOKED_TOKEN_USED` | 使用已登出的權杖 | `TOKEN_REJECTED`，reason 為 `revoked`、`signed_out` | `Subject` | High |

#### 3.9.2 成立、累計與結案

- 背景工作每 30 秒一輪（`BackgroundJobs:SecurityAlertInterval`）。窗口起點是目前時間取整到分鐘再減 `windowMinutes`。窗口內某目標的次數達門檻且沒有未結案告警時成立；同一類型與目標最多一筆未結案。
- 事件沒有目標（`overflow` 或來源不明）時 `target` 為 null，照樣成立。
- `count` 是告警開始以來的累計（含之後未達門檻的量），依事件列的起始分鐘計。
- 同類型同目標結案之後，`lastSeenAt` 不晚於最近一次結案時間的事件列不再計入。跨越結案時刻、之後仍在累加的那一列整列計入（寧可多報）。
- 每種類型未結案告警最多 1,000 筆（`target` 為 null 的不占名額）。超出時不再為其他目標開告警，該輪由背景工作記錄警告，被擋下的目標併入 `target` 為 null 的告警：沒有未結案的就新增一筆，`count` 含當輪被擋目標（至多 100 個）在窗口內的合計；已有的只更新 `lastSeenAt` 並依冷卻時間再通知，`count` 不因被擋目標增加。
- 未結案且 `lastSeenAt` 早於 7 天前的告警由每日的資料保留工作結案：`resolvedBy`＝`system`、`resolution`＝`7 天沒有再發生，系統自動結案`，不再通知，不逐筆產生稽核。停用中規則的告警同樣適用。
- 結案超過 `securityEventRetentionDays` 的告警刪除；未結案的不刪。

#### 3.9.3 通知

- 經既有通知管道送出，`tenantId`＝`platform`；`data` 含 `type`、`severity`、`alertCount`、`recipientRole`＝`SecurityAdmin`，只有一個告警時另有 `alertId`、`count`、`target`（沒有目標時省略）。
- 同一規則等待中的告警合併成一則，列出次數最多的 10 個目標；同一規則兩則之間至少隔 5 分鐘。送出失敗於下一輪重送（可能重送，不會漏送）。
- `Open` 的告警仍達門檻、距上次通知已滿冷卻時間、且之後有新事件時再次通知。確認或結案後不再通知。

#### 3.9.4 GET /admin/security-alerts — 查詢告警

`ListSecurityAlerts`。`threshold`、`windowMinutes` 是成立當時的規則值。`tenantId` 只出現在 `Subject`、`Key` 類。

#### 3.9.5 POST /admin/security-alerts/{alertId}/acknowledge、/resolve

`AcknowledgeSecurityAlert`（僅 `Open`）、`ResolveSecurityAlert`（`Open`、`Acknowledged`）。稽核動作 `SECURITY_ALERT_ACKNOWLEDGED`、`SECURITY_ALERT_RESOLVED`（租戶 `platform`）。

#### 3.9.6 GET／PUT /admin/security-alert-settings — 告警設定

`GetSecurityAlertSettings`、`UpdateSecurityAlertSettings`。欄位與範圍見 OpenAPI。

PUT 整份取代，五種類型各恰好一條；`version` 不符回 409 `CONFLICT`。值沒有改變時不寫入、不稽核。變更產生稽核 `SECURITY_ALERT_SETTINGS_CHANGED`（租戶 `platform`，before／after 為冷卻時間與規則）。

---

## 4. Data Plane API（Internal）

> **用途**：Gateway 在每次 API 請求時呼叫，執行金鑰驗證與存取控制。
> **認證**：帶 `KeyValidator` 角色的 JWT（過渡期含 `System`，§2.1；ADR-024）。
> **效能要求**：延遲直接影響所有業務 API。驗收門檻為 P99 < 50ms 且 ≥ 100 RPS（ADR-017 Implementation Rule 6）。本系統不快取驗證結果。

---

### 4.1 POST /api/internal/v1/validate-key — 金鑰驗證

`ValidateKey`。欄位與錯誤碼見 OpenAPI；串接步驟見 [SOP-04](../sop/sop-04-gateway-integration.md)。

#### Request

- `apiKey` 與 `signature` 恰好給一個（`VALIDATION_ERROR:credential_ambiguous`）。
- 呼叫本身有誤（缺必填欄位、`bodySha256` 不是 32 bytes 的 Base64、`environment` 不是 `Sandbox`／`Production`）回 400 Problem Details，不走 200 的判定結果。
- `environment` 由 Gateway 自己的設定決定，不取自使用方的請求（ADR-058）。

**Gateway 對 `requestedScope` 的義務**（系統無從查核它是否對應實際被呼叫的資源，`Bearer` 與簽章請求皆適用）：決定它所用的路徑解讀必須與上游相同。路徑含可省略的百分比編碼（unreserved 字元被編碼）、`;` 參數、`.`／`..` 片段、編碼斜線（`%2F`、`%5C`）者應拒絕，不呼叫驗證，也不由 Gateway 改寫後放行；路由規則比對採最長前綴，不依設定順序。

#### 簽章請求（ADR-037）

**Gateway 怎麼填 `signature`**

- `authority`：使用方對外看到的主機名稱（含非預設埠），不是改寫後的上游位址。只支援 https；系統比對前轉小寫並只去掉 `:443`。設有 `SignatureValidation:AllowedAuthorities` 時只接受清單內的值。
- `path`、`query`：原始、未解碼。`path` 空值視為 `/`。`query` 含開頭 `?`；`null`、`""`、`"?"` 都代表沒有 query（簽章基底中為 `?`），其他值不以 `?` 開頭回 400 `VALIDATION_ERROR:query_invalid`。
- `bodySha256`：Gateway 對實際收到的內容（無內容即空字串）計算，**不得抄 header**。等於空位元組的雜湊代表沒有內容。
- `signatureInput`、`signature`：同名欄位多行時以 `, ` 串接。
- 帶 `Content-Encoding` 的請求不在 profile 內：Gateway 回 415，不呼叫驗證。

**簽章 profile**

- 必簽 `@method`、`@authority`、`@path`、`@query`，有內容時加 `content-digest`、`content-type`（沒有內容時不強制，但列入簽章者仍須存在且正確）。不接受其他元件、重複元件或元件參數。
- 必填參數 `created`、`nonce`（22–128 個 base64url 字元）、`keyid`（金鑰的 `keyId`）、`tag="apikeymgmt-v1"`；`expires`、`alg`（只能是 `ecdsa-p384-sha384`）可選；不接受其他參數。
- `@signature-params` 行由解析後的結構依 RFC 9421 §2.3 重新序列化，參數順序照送來的。
- 簽章為 96 bytes 的 r‖s。`created` 可早於現在至多 300 秒、晚於現在至多 60 秒。
- 帶本 tag 的簽章必須恰有一個。結構化欄位的重複鍵一律拒絕。

#### 檢查順序

先通過的才往下查，回第一個不通過的 `errorCode`。

**確認身分**

- `Bearer`：格式（前綴、長度、checksum，`KEY_FORMAT_INVALID`）→ 雜湊比對（`KEY_NOT_FOUND`，不區分「不存在」與「錯誤」以防列舉）。
- 簽章：解析 → `authority` 清單 → `keyid` 找公鑰 → 驗簽 → 時間窗（以上失敗一律 `SIGNATURE_INVALID`，不細分）→ 內容摘要（`CONTENT_DIGEST_MISMATCH`）→ 寫入 nonce（`SIGNATURE_REPLAYED`）。

**確認可否使用**（兩種憑證相同）

| 順序 | 檢查 | errorCode | HTTP hint |
|:--|:--|:--|:--|
| 1 | 租戶暫停且 `suspendedTenantBlocksKeys` 為 true（§3.7），或租戶查無資料 | `TENANT_SUSPENDED` | 403 |
| 2 | 金鑰已撤銷 | `KEY_REVOKED` | 401 |
| 3 | 金鑰已到期 | `KEY_EXPIRED` | 401 |
| 4 | 輪替中且寬限期已過 | `KEY_REVOKED` | 401 |
| 5 | 狀態不是 `Active` 或 `Rotating` | `KEY_INACTIVE` | 401 |
| 6 | 金鑰的環境與請求的 `environment` 不同 | `ENVIRONMENT_MISMATCH` | 403 |
| 7 | 來源 IP 不在白名單 | `IP_NOT_ALLOWED` | 403 |
| 8 | scope 不含 `requestedScope`（完全相符比對） | `SCOPE_INSUFFICIENT` | 403 |
| 9 | `Bearer` 金鑰持有需要簽章的 scope | `SIGNATURE_REQUIRED` | 401 |

- `TENANT_SUSPENDED`、`ENVIRONMENT_MISMATCH`、`SIGNATURE_REQUIRED` 不計入金鑰的失敗指標（例如 Gateway 環境設錯不會讓金鑰被鎖定），安全事件照常記錄。恢復租戶後立即可用。
- 通過驗簽的簽章請求不論結果只能送一次；重試必須重新簽章。

#### Response — 驗證成功 `200 OK`

- `tenantId`、`consumerId` 可由 Gateway 注入下游 Header（`X-Tenant-Id`、`X-Consumer-Id`）。
- `rateLimitConfig` 的限流與配額由 Gateway 執行。
- 簽章請求的 `cacheable` 為 `false`，Gateway 不得快取；`Bearer` 為 `true`。

#### Response — 驗證失敗

HTTP 狀態仍是 `200`，本文只有 `valid`、`errorCode`、`httpStatusHint`。Gateway 依 `httpStatusHint` 回應使用方：401 是身分辨識失敗（金鑰無效），403 是金鑰有效但不允許。
