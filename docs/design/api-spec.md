# API 金鑰管理系統 — API Specification

> 本文件定義系統所有 REST API Endpoint 的契約規格。
> API 設計與 [Context Map](./design-doc.md#32-context-map) 嚴格對齊，每個 BC 擁有獨立的 Endpoint 群組。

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
| Data Plane | `/api/internal/v1/...` | Gateway 金鑰驗證（mTLS） | 極高 |

---

## 2. 共用規範

### 2.1 認證與授權

**Control Plane（管理 API）：**

| Header | 格式 |
|:-------|:-----|
| `Authorization` | `Bearer {JWT}` |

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

**角色與可存取範圍：**

| 角色 | 說明 | 可存取前綴 |
|:-----|:-----|:-----------|
| PlatformAdmin | 平台超級管理員 | `/admin/*`、所有 `/tenants/*` |
| SecurityAdmin | 安全管理員 | `/admin/detection-rules`、`/admin/tenants`（列表）、`/tenants/*/alerts`、`/tenants/*/audit-logs`、金鑰與 Consumer 的唯讀查詢、金鑰暫停／恢復／撤銷／解鎖 |
| TenantAdmin | 租戶管理員 | `/tenants/{own-tenantId}/*` |
| Consumer | API 消費者 | `/tenants/{own-tenantId}/consumers/{own-consumerId}/keys`、`/tenants/{own-tenantId}/keys/{own-keys}/*` |

> TenantId 取自 URL path 並與 JWT claims 交叉驗證，防止 IDOR。

**授權判定規則（ADR-033 §2）：**

1. 角色以各端點的 Authorization 列為準，上表僅為概覽；PlatformAdmin 另可存取所有 `/tenants/*`。
2. 路徑含 `{tenantId}` 時，除平台級角色（PlatformAdmin、SecurityAdmin）與過渡期的 `System` 外，任何角色的 `tenantId` claim 都必須相符，否則 403 `FORBIDDEN`。
3. Consumer 限自身：路徑含 `{consumerId}` 時比對 `consumerId` claim；路徑只有 `{keyId}` 時比對金鑰擁有者。缺少 claim 一律拒絕。

**機器角色（服務對服務）：**

| 角色 | 唯一可呼叫的端點 | 呼叫端 |
|:-----|:-----------------|:-------|
| `KeyValidator` | `POST /api/internal/v1/validate-key` | Gateway／Sidecar |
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

所有錯誤遵循 [RFC 9457 Problem Details](https://www.rfc-editor.org/rfc/rfc9457.html)：

```json
{
  "type": "https://api.example.com/errors/validation-error",
  "title": "Validation Error",
  "status": 400,
  "detail": "The 'name' field is required.",
  "errorCode": "VALIDATION_ERROR",
  "errors": [
    { "field": "name", "message": "Name is required." }
  ],
  "traceId": "abc-123-def"
}
```

**共用錯誤碼：**

| errorCode | HTTP Status | 說明 |
|:----------|:------------|:-----|
| VALIDATION_ERROR | 400 | 輸入驗證失敗（`errors` 陣列含各欄位錯誤）；查詢字串、游標或 request body 含 U+0000 亦同（所有端點一致） |
| UNAUTHORIZED | 401 | 認證失敗或缺少 Token。沒帶 Bearer token 時附 `WWW-Authenticate: Bearer realm="apikeymgmt"`；token 無效時附 `Bearer realm="apikeymgmt", error="invalid_token"`，不附原因 |
| TOKEN_REVOKED | 401 | 權杖已登出（§3.8.3），或使用者已被強制登出（§3.8.4）。附 `WWW-Authenticate: Bearer error="invalid_token"`，須取得新的權杖 |
| SERVICE_UNAVAILABLE | 503 | OIDC 模式啟動後尚未取得 IdP 的簽章金鑰，無法驗證 Bearer token；或 validate-key 超過單一副本的同時處理上限（ADR-038 §3，請求未被處理、nonce 未消耗，可用原請求重送）；或資料庫暫時性錯誤（簽章請求重送後若回 `SIGNATURE_REPLAYED`，須重新簽章）。附 `Retry-After` |
| FORBIDDEN | 403 | 無權限執行此操作。附 `WWW-Authenticate: Bearer error="insufficient_scope"` |
| RESUME_REQUIRES_SECURITY_ADMIN | 403 | 金鑰由資安層級（SecurityAdmin／PlatformAdmin）暫停，TenantAdmin 不能恢復（§3.2.6） |
| NOT_FOUND | 404 | 資源不存在 |
| CONFLICT | 409 | 業務規則衝突（名稱重複、狀態不允許等） |
| PAYLOAD_TOO_LARGE | 413 | request body 超過 1 MiB（所有端點一致；認證與授權先於本檢查，未認證回 401） |
| RATE_LIMITED | 429 | 超過管理 API 的每分鐘次數（§2.8）。請求未被處理，附 `Retry-After`（整數秒，至少 1） |
| INTERNAL_ERROR | 500 | 伺服器內部錯誤 |

> 同一資源的並行寫入衝突（樂觀並行、唯一鍵衝突）回 409 `CONFLICT`，呼叫端重讀後可重試（ADR-033 §3）。

> 各 BC 可擴展自訂 errorCode（如 `KEY_IN_TERMINAL_STATE`），HTTP Status 使用最接近語意的標準碼。

### 2.3 分頁

所有集合查詢使用 **Cursor-based** 分頁：

**Request Query Parameters：**

| 參數 | 類型 | 預設 | 說明 |
|:-----|:-----|:-----|:-----|
| `pageSize` | Integer | 20 | 每頁筆數（上限 100） |
| `cursor` | String? | — | 分頁游標（首次查詢不傳） |

**Response 格式：**

```json
{
  "data": [ ... ],
  "pagination": {
    "nextCursor": "eyJpZCI6MTAwfQ==",
    "hasMore": true,
    "totalCount": 250
  }
}
```

- `nextCursor` 為 `null` 時表示已到最後一頁
- `totalCount` 為符合篩選條件的總筆數

### 2.4 Common Headers

| Header | 方向 | 必填 | 說明 |
|:-------|:-----|:-----|:-----|
| `Authorization` | Request | 是 | Bearer JWT（Control Plane） |
| `Content-Type` | Both | 是 | `application/json` |
| `X-Request-Id` | Request | 否 | 客戶端請求追蹤 ID（未提供則伺服器自動產生） |
| `X-Correlation-Id` | Both | 否 | 關聯 ID，追蹤同一業務流程；請求值為合法 UUID 時沿用，否則伺服器每請求產生一個，回應一律帶回 |
| `Cache-Control` | Response | — | 所有回應（含錯誤與健康檢查）一律 `no-store` |

### 2.5 HTTP Status Code 慣例

| 場景 | Status Code |
|:-----|:------------|
| 建立資源成功 | `201 Created` |
| 查詢 / 更新 / 狀態轉換成功 | `200 OK` |
| 無回應主體的成功操作 | `204 No Content` |
| 非同步任務已接受 | `202 Accepted` |

### 2.6 URL 命名慣例

- 路徑使用 **kebab-case**（`/audit-logs`、`/ip-allowlist`）
- JSON 屬性使用 **camelCase**（`tenantId`、`createdAt`）
- 集合名詞使用**複數**（`/keys`、`/consumers`、`/alerts`）
- 時間格式一律 **ISO 8601**（`2024-01-01T00:00:00Z`）
- Duration 格式使用 **ISO 8601**（`PT24H`、`PT1H`）

### 2.7 欄位上限

超過上限回 `400`，不做截斷。字串長度以 UTF-16 code unit 計。

| 欄位 | 上限 | errorCode |
|:-----|:-----|:----------|
| `ipAllowlist` | 500 筆 | `VALIDATION_ERROR:ip_allowlist_too_many` |
| `scopes` | 100 筆 | `VALIDATION_ERROR:scopes_too_many` |
| `reason`（撤銷、暫停金鑰、鎖定、暫停租戶） | 1000 字元 | `VALIDATION_ERROR:reason_too_long` |
| `resolution` | 1000 字元 | `VALIDATION_ERROR:resolution_too_long` |
| `description`（Consumer） | 1000 字元 | `VALIDATION_ERROR:description_too_long` |
| `evidence`（鎖定） | 序列化後 16 KiB（UTF-8） | `VALIDATION_ERROR:evidence_too_large` |

### 2.8 管理 API 限速

每個副本各自計數（N 個副本的實際上限最多為 N 倍）。這不是 API 金鑰的限流（§3.3，由 Gateway 執行）。

| `reason` | 對象 | 平台設定（§3.7） | 預設／分鐘 |
|:--|:--|:--|:--|
| `user` | 每個登入者（權杖的 `sub`）的所有管理端點 | managementRequestsPerMinute | 300 |
| `heavy` | 每個登入者的較重操作；同時計入上一項 | heavyOperationsPerMinute | 30 |
| `anonymous` | 每個來源位址沒有權杖或權杖無效的請求 | anonymousRequestsPerMinute | 60 |

- 登出（`DELETE /console/sessions`，§3.8.3）不計入 `user` 的額度，每個權杖另有同樣大小的一份，超過時 `reason` 仍記 `user`：持有權杖副本的人不能靠打空額度讓本人無法登出，包括本人之後重新登入的那一次。
- token bucket：容量為每分鐘次數，依同一速率連續補充。超過回 429 `RATE_LIMITED` 與 `Retry-After`。被 `heavy` 擋下的請求不計入 `user`。
- 較重操作：建立金鑰、輪替金鑰、申請稽核匯出、下載稽核匯出、註冊 Consumer、註冊團隊、登錄 scope、申請存取授權、強制登出使用者。\n- 已登出或已強制登出的權杖不扣本人的額度：副本拒絕過一次之後記住它（只記 `header.payload` 的雜湊，到權杖到期為止，最多 10,000 筆），之後它的請求改扣來源位址的匿名額度（登出端點同樣）。只記「拒絕」，沒記住的照常查資料庫，不影響立即生效。
- 不限速：`/api/internal/*`、`/internal/*`、`/health/*`。其他請求都計入，含對不到任何端點的路徑。
- 來源位址：IPv6 以 /64 為一組；沒有來源位址的請求算同一組。管理介面或 Ingress 後方需設定 `ForwardedHeaders:KnownNetworks`，否則所有匿名請求共用代理的額度。
- 設定值每個副本快取 10 秒，改變後不必重啟；讀不到時沿用上次的值，從未讀到則用預設值。
- 被拒絕的請求記安全事件 `RATE_LIMITED`（不寫一般日誌）；帶了無效權杖而被限速的請求，另外照原因記 `TOKEN_REJECTED`，「偽造登入權杖」告警因此不受限速影響。指標 `apikeymgmt.management.rate_limited`（標籤 `kind`＝上表 `reason`）。
- 設定檔 `ManagementRateLimit:Enabled`（預設 `true`）可整個關閉；值不是 `true`／`false` 時拒絕啟動，非 Development 關閉時啟動記 Warning。

---

## 3. Control Plane APIs

### 3.1 Tenant Management

> **BC 對照**：[Tenant Management Detailed Design](../detailed-design/tenant-management.md)
> **整合關係**：I1 — Key Lifecycle 以 Conformist 模式同步查詢 TM 驗證身份

---

#### 3.1.1 POST /admin/tenants — 建立租戶

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin |
| Command | C1: CreateTenant |

**Request Body：**

```json
{
  "name": "Acme Corp"
}
```

**Response `201 Created`：**

```json
{
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "Acme Corp",
  "status": "Active",
  "createdAt": "2024-01-15T10:30:00Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| VALIDATION_ERROR | 400 | `name` 為空 |
| TENANT_NAME_DUPLICATE | 409 | `name` 已存在（INV-1） |

---

#### 3.1.2 GET /admin/tenants/{tenantId} — 查詢租戶

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin |

**Response `200 OK`：**

```json
{
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "Acme Corp",
  "status": "Active",
  "createdAt": "2024-01-15T10:30:00Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Tenant 不存在 |

---

#### 3.1.2a GET /admin/tenants — 列出租戶

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin |

**Query Parameters：**

| 參數 | 類型 | 說明 |
|:-----|:-----|:-----|
| `status` | String? | 篩選狀態（`Active` / `Suspended`） |
| `name` | String? | 名稱包含比對，不分大小寫；`%`、`_` 視為一般字元 |
| `pageSize` | Integer? | 分頁大小 |
| `cursor` | String? | 分頁游標 |

**Response `200 OK`：** 分頁外形（§2.3），`data` 元素同 §3.1.2 回應，依 `createdAt` 由新到舊。

---

#### 3.1.3 POST /admin/tenants/{tenantId}/suspend — 暫停租戶

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin |
| Command | C2: SuspendTenant |

**Request Body：**

```json
{
  "reason": "Payment overdue"
}
```

**Response `200 OK`：**

```json
{
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "Acme Corp",
  "status": "Suspended"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Tenant 不存在 |
| INVALID_STATE_TRANSITION | 409 | status ≠ Active（INV-2） |

---

#### 3.1.4 POST /admin/tenants/{tenantId}/reactivate — 重新啟用租戶

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin |
| Command | C3: ReactivateTenant |

**Response `200 OK`：**

```json
{
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "Acme Corp",
  "status": "Active"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Tenant 不存在 |
| INVALID_STATE_TRANSITION | 409 | status ≠ Suspended（INV-2） |

---

#### 3.1.5 POST /tenants/{tenantId}/consumers — 註冊 Consumer

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, PlatformAdmin |
| Command | C4: RegisterConsumer |

**Request Body：**

```json
{
  "name": "Order Service",
  "description": "Handles order processing"
}
```

**Response `201 Created`：**

```json
{
  "consumerId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "Order Service",
  "description": "Handles order processing",
  "createdAt": "2024-01-15T11:00:00Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| VALIDATION_ERROR | 400 | `name` 為空 |
| TENANT_SUSPENDED | 403 | Tenant 狀態為 Suspended（INV-3） |
| CONSUMER_NAME_DUPLICATE | 409 | 同 Tenant 內 `name` 已存在（INV-4） |

---

#### 3.1.6 GET /tenants/{tenantId}/consumers — 查詢 Consumer 列表

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, PlatformAdmin, SecurityAdmin |

**Query Parameters：**

| 參數 | 類型 | 說明 |
|:-----|:-----|:-----|
| `pageSize` | Integer? | 分頁大小 |
| `cursor` | String? | 分頁游標 |

**Response `200 OK`：**

```json
{
  "data": [
    {
      "consumerId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
      "tenantId": "550e8400-e29b-41d4-a716-446655440000",
      "name": "Order Service",
      "description": "Handles order processing",
      "createdAt": "2024-01-15T11:00:00Z"
    }
  ],
  "pagination": {
    "nextCursor": null,
    "hasMore": false,
    "totalCount": 1
  }
}
```

---

#### 3.1.7 GET /tenants/{tenantId}/consumers/{consumerId} — 查詢單一 Consumer

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, Consumer（限自身）, PlatformAdmin, SecurityAdmin |

**Response `200 OK`：**

```json
{
  "consumerId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "Order Service",
  "description": "Handles order processing",
  "createdAt": "2024-01-15T11:00:00Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Consumer 不存在或不屬於該 Tenant |

---

#### 3.1.8 PUT /tenants/{tenantId}/consumers/{consumerId} — 更新 Consumer

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, PlatformAdmin |
| Command | C5: UpdateConsumer |

**Request Body：**

```json
{
  "name": "Order Service v2",
  "description": "Updated order processing service"
}
```

> 所有欄位皆須提供（full replacement）。

**Response `200 OK`：**

```json
{
  "consumerId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "Order Service v2",
  "description": "Updated order processing service",
  "createdAt": "2024-01-15T11:00:00Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Consumer 不存在 |
| CONSUMER_NAME_DUPLICATE | 409 | 同 Tenant 內 `name` 已存在（INV-4） |

---

<!-- 以下章節將依 Deep Dive 模式逐步展開 -->

### 3.2 Key Lifecycle

> **BC 對照**：[Key Lifecycle Detailed Design](../detailed-design/key-lifecycle.md)
> **整合關係**：I1（查詢 TM）、I2（同一交易建立 Policy）、I3/I4（發布事件至 Audit/Monitoring）
>
> **不暴露的 Command**：C3 LockKey（Monitoring 內部觸發 I6，內部端點見 §3.2.10）、C8 ExpireKey / C9 CompleteGracePeriod（System Agent Job）

---

#### 3.2.1 POST /tenants/{tenantId}/consumers/{consumerId}/keys — 建立 API 金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, Consumer（限自身 consumerId）, PlatformAdmin |
| Command | C1: CreateApiKey |

**Request Body：**

```json
{
  "name": "order-service-key",
  "environment": "Production",
  "scopes": ["orders:read", "orders:write"],
  "expiresAt": "2024-07-15T10:30:00Z"
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `name` | String | 是 | 金鑰名稱，同一 Consumer + Environment 內不可重複 |
| `environment` | String | 是 | `Sandbox` 或 `Production` |
| `grantId` | UUID | 否 | 使用別團隊 scope 時必填（§3.6） |
| `scopes` | String[] | 是 | 至少一個，須在 Scope Registry 中存在 |
| `expiresAt` | Timestamp | 是 | 必須在未來且不超過最大允許有效期 |
| `credentialType` | String | 否 | `Bearer` 或 `Signature`（ADR-037）。未給時：任一 scope 需要簽章則為 `Signature`，否則 `Bearer`。建立後不可變 |
| `publicKey` | String | `Signature` 時必填 | P-384 的 SPKI PEM（`-----BEGIN PUBLIC KEY-----`，最長 1,024 字元）。只收未壓縮點的編碼（壓縮點、顯式參數一律拒絕）；私鑰、憑證、其他曲線（含 P-256）一律拒絕；`Bearer` 帶此欄位也拒絕。thumbprint 由解析後的座標計算，與輸入文字無關 |

**Response `201 Created`：**

```json
{
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "consumerId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "order-service-key",
  "keyPrefix": "acme_prod",
  "truncatedKey": "...a9B3",
  "environment": "Production",
  "scopes": ["orders:read", "orders:write"],
  "lifecycleStatus": "Active",
  "policyId": "d4e5f6a7-b8c9-0123-4567-890abcdef012",
  "createdAt": "2024-01-15T12:00:00Z",
  "expiresAt": "2024-07-15T10:30:00Z",
  "rawKey": "acme_prod_a1b2c3d4e5f6g7h8i9j0k1l2m3n4o5p6_xY9z"
}
```

> ⚠️ **Display Once**：`rawKey` 僅在此回應中出現一次，後續查詢不再回傳。客戶端必須立即安全儲存。

回應另含 `credentialType`。`Signature` 金鑰沒有 `rawKey`，`keyPrefix`、`truncatedKey` 為 `null`，改含 `publicKeyThumbprint`（RFC 7638，base64url）與 `algorithm`（`ecdsa-p384-sha384`）。列表、搜尋與詳情同樣回 `credentialType`、`algorithm`、`publicKeyThumbprint`（`Bearer` 後兩者為 `null`）；列表與搜尋可用 `credentialType` 篩選。

輪替（§3.2.4）：`Signature` 金鑰的 body 必附新的 `publicKey`，不得沿用舊公鑰；`Bearer` 金鑰帶 `publicKey` 會被拒絕。持有需簽章 scope 的 `Bearer` 金鑰不能輪替（`SIGNATURE_REQUIRED_BY_SCOPE`），須另建 `Signature` 金鑰。送與舊金鑰相同的公鑰回 409 `PUBLIC_KEY_ALREADY_REGISTERED`。

輪替回應的 `newKey` 與建立回應同外形：一律含 `credentialType`；`Signature` 金鑰省略 `rawKey` 欄位（不是 `null`），含 `publicKeyThumbprint`、`algorithm`，`keyPrefix`、`truncatedKey` 為 `null`。`Bearer` 金鑰的列表、搜尋與詳情回 `credentialType: "Bearer"`。

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| VALIDATION_ERROR | 400 | 欄位驗證失敗（name 空、scopes 空、expiresAt 已過期等） |
| TENANT_NOT_FOUND | 404 | Tenant 不存在（I1） |
| CONSUMER_NOT_FOUND | 404 | Consumer 不存在或不屬於該 Tenant（I1） |
| TENANT_SUSPENDED | 403 | Tenant 已暫停（I1） |
| KEY_LIMIT_EXCEEDED | 409 | 同 Consumer + Environment 下 Active 金鑰數達上限 |
| KEY_NAME_DUPLICATE | 409 | 同 Consumer + Environment 下名稱重複 |
| SCOPE_NOT_FOUND | 422 | Scope 不存在於 Registry |
| EXPIRES_AT_EXCEEDS_MAX | 422 | 超過該環境的最長效期（§3.7 `maxKeyValidityDays*`） |
| VALIDATION_ERROR:public_key_invalid | 400 | `Signature` 未附公鑰，或不是 P-384 SPKI PEM（回應與日誌不含輸入內容） |
| VALIDATION_ERROR:public_key_unexpected | 400 | `Bearer` 金鑰帶了 `publicKey` |
| SIGNATURE_REQUIRED_BY_SCOPE | 422 | 要求 `Bearer` 但 scope 需要簽章 |
| PUBLIC_KEY_ALREADY_REGISTERED | 409 | 同一租戶已登記過此公鑰（含已撤銷的金鑰）。其他租戶的登記不影響，也不透露 |

---

#### 3.2.2 GET /tenants/{tenantId}/consumers/{consumerId}/keys — 查詢 Consumer 的金鑰列表

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, Consumer（限自身）, PlatformAdmin |

**Query Parameters：**

| 參數 | 類型 | 說明 |
|:-----|:-----|:-----|
| `environment` | String? | 篩選環境（`Sandbox` / `Production`） |
| `status` | String? | 篩選狀態（`Active` / `Rotating` / `Locked` / `Suspended` / `Expired` / `Revoked`） |
| `pageSize` | Integer? | 分頁大小 |
| `cursor` | String? | 分頁游標 |

**Response `200 OK`：**

```json
{
  "data": [
    {
      "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
      "name": "order-service-key",
      "keyPrefix": "acme_prod",
      "truncatedKey": "...a9B3",
      "environment": "Production",
      "scopes": ["orders:read", "orders:write"],
      "lifecycleStatus": "Active",
      "suspendedBySecurity": false,
      "createdAt": "2024-01-15T12:00:00Z",
      "expiresAt": "2024-07-15T10:30:00Z",
      "lastUsedAt": "2024-01-20T08:30:00Z"
    }
  ],
  "pagination": {
    "nextCursor": null,
    "hasMore": false,
    "totalCount": 1
  }
}
```

> 列表不回傳 `policyId`、`successorKeyId` 等詳細欄位，需查詢單一金鑰取得。
>
> `suspendedBySecurity`：本次暫停由資安層級下達，只在 `Suspended` 時可能為 `true`（§3.2.5；§3.2.2a、§3.2.3 同）。
>
> `truncatedKey` 為 `...` 加金鑰末四碼（屬 checksum）；導入該欄位前建立的金鑰沒有末四碼，回 `null`（§3.2.3 同）。任何查詢回應都不含金鑰雜湊或明文。

---

#### 3.2.2a GET /tenants/{tenantId}/keys — 跨 Consumer 搜尋金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, SecurityAdmin, PlatformAdmin |

**Query Parameters：**

| 參數 | 類型 | 說明 |
|:-----|:-----|:-----|
| `status` | String? | 同 §3.2.2 |
| `environment` | String? | 同 §3.2.2 |
| `consumerId` | String? | 只列該 Consumer 的金鑰 |
| `name` | String? | 名稱包含比對，不分大小寫；`%`、`_` 視為一般字元 |
| `expiresBefore` | Timestamp? | `expiresAt` 早於該時間 |
| `unusedSince` | Timestamp? | `lastUsedAt` 早於該時間，或從未使用且 `createdAt` 早於該時間 |
| `pageSize` | Integer? | 分頁大小 |
| `cursor` | String? | 分頁游標 |

**Response `200 OK`：** 分頁外形（§2.3），`data` 元素同 §3.2.2 再加 `consumerId`，依 `createdAt` 由新到舊。

---

#### 3.2.3 GET /tenants/{tenantId}/keys/{keyId} — 查詢單一金鑰詳情

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, Consumer（限自身金鑰）, PlatformAdmin, SecurityAdmin |

**Response `200 OK`：**

```json
{
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "consumerId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "name": "order-service-key",
  "keyPrefix": "acme_prod",
  "truncatedKey": "...a9B3",
  "environment": "Production",
  "scopes": ["orders:read", "orders:write"],
  "lifecycleStatus": "Rotating",
  "suspendedBySecurity": false,
  "policyId": "d4e5f6a7-b8c9-0123-4567-890abcdef012",
  "createdAt": "2024-01-15T12:00:00Z",
  "expiresAt": "2024-07-15T10:30:00Z",
  "lastUsedAt": "2024-01-20T08:30:00Z",
  "successorKeyId": "b2c3d4e5-f6a7-8901-bcde-f12345678901",
  "predecessorKeyId": null,
  "graceDeadline": "2024-01-22T12:00:00Z"
}
```

> `successorKeyId`、`predecessorKeyId`、`graceDeadline` 僅在輪替相關狀態有值，其他狀態為 `null`。

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰不存在或不屬於該 Tenant |

---

#### 3.2.4 POST /tenants/{tenantId}/keys/{keyId}/rotate — 輪替金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, Consumer（限自身金鑰）, PlatformAdmin |
| Command | C2: RotateKey |

**Request Body：**

```json
{
  "gracePeriod": "PT24H"
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `gracePeriod` | Duration | 否 | 新舊金鑰並行的寬限期，未提供則使用系統預設值（24 小時）；上限為平台設定 `maxGracePeriodDays`（§3.7，預設 7 天） |
| `grantId` | UUID | 否 | 未提供時沿用原金鑰的授權（§3.6） |

**Response `200 OK`：**

```json
{
  "oldKey": {
    "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
    "lifecycleStatus": "Rotating",
    "graceDeadline": "2024-01-22T12:00:00Z",
    "successorKeyId": "b2c3d4e5-f6a7-8901-bcde-f12345678901"
  },
  "newKey": {
    "keyId": "b2c3d4e5-f6a7-8901-bcde-f12345678901",
    "name": "order-service-key",
    "keyPrefix": "acme_prod",
    "truncatedKey": "...xK7m",
    "environment": "Production",
    "scopes": ["orders:read", "orders:write"],
    "lifecycleStatus": "Active",
    "policyId": "e5f6a7b8-c901-2345-6789-0abcdef12345",
    "createdAt": "2024-01-21T12:00:00Z",
    "expiresAt": "2024-07-15T10:30:00Z",
    "predecessorKeyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
    "rawKey": "acme_prod_q9w8e7r6t5y4u3i2o1p0a1s2d3f4g5h6_mN3x"
  }
}
```

> ⚠️ **Display Once**：`newKey.rawKey` 僅在此回應中出現一次。

新金鑰的 IP 白名單與速率限制複製自原金鑰。

**新金鑰沿用原金鑰的 `expiresAt`，輪替不會延長效期。** 輪替用來更換憑證；快到期時要另外建立新金鑰（§3.2.1），換用後再撤銷舊的，步驟見 `docs/sop/sop-13-api-consumer-onboarding.md` 步驟 8。

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰不存在 |
| FORBIDDEN | 403 | 操作者 role 非 TenantAdmin／Consumer，或 Consumer 對非自身金鑰輪替（權限不足） |
| INVALID_STATE_TRANSITION | 409 | 金鑰狀態非 Active |
| ROTATION_IN_PROGRESS | 409 | 同 Consumer + Environment 下已有 Rotating 金鑰（INV-4） |
| KEY_ALREADY_EXPIRED | 409 | 金鑰已到期，無法輪替 |
| POLICY_NOT_FOUND | 409 | 原金鑰查無存取策略（資料異常） |
| TENANT_NOT_FOUND | 404 | Tenant 不存在（I1） |
| TENANT_SUSPENDED | 403 | Tenant 已暫停（I1） |
| CONSUMER_NOT_FOUND | 404 | 原金鑰的 Consumer 不存在（I1） |
| VALIDATION_ERROR | 400 | `gracePeriod` 格式錯誤、非正值或超過 `maxGracePeriodDays` |

---

#### 3.2.5 POST /tenants/{tenantId}/keys/{keyId}/suspend — 暫停金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, TenantAdmin, PlatformAdmin |
| Command | C5: SuspendKey |

**Request Body：**

```json
{
  "reason": "Suspicious activity under investigation",
  "includeRotationPair": false
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `reason` | String | 是 | 暫停原因 |
| `includeRotationPair` | Boolean | 否 | 省略即 `false`。`true` 時一併暫停同一次輪替的另一把（見下） |

**Response `200 OK`：**

```json
{
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "lifecycleStatus": "Suspended",
  "suspendedBy": "user-admin-001",
  "reason": "Suspicious activity under investigation",
  "pairedKeyId": null
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰不存在 |
| FORBIDDEN | 403 | 操作者 role 非 SecurityAdmin／TenantAdmin（權限不足） |
| INVALID_STATE_TRANSITION | 409 | 金鑰狀態非 Active 或 Rotating（INV-6）；資安層級接手租戶的暫停除外（見下） |
| HUMAN_ACTOR_REQUIRED | 422 | System actor 嘗試暫停（僅限人為操作） |

---

輪替中的金鑰也可暫停：暫停期間驗證一律失敗，`graceDeadline` 不變，到期仍完成輪替（撤銷），同 Consumer + Environment 仍不能開始另一次輪替。恢復時回到 `Rotating`。

**暫停分級：** 操作者為 SecurityAdmin 或 PlatformAdmin 時，這次暫停屬資安層級（`suspendedBySecurity: true`），TenantAdmin 不能恢復。資安層級可以對「由租戶暫停」的金鑰再下一次暫停，接手為資安暫停（否則租戶管理員搶先自行暫停即可避開）；已是資安暫停、或操作者為 TenantAdmin 時回 `INVALID_STATE_TRANSITION`。`KeySuspended` 事件帶 `bySecurity`，稽核記錄的 after 為 `suspendedBySecurity`。恢復、撤銷、到期時清除。TenantAdmin 仍可撤銷資安暫停的金鑰。

**一併暫停輪替的另一把（`includeRotationPair: true`）：** 指定的是舊金鑰時，另一把是 `successorKeyId`；指定的是新金鑰時，另一把是 `predecessorKeyId`，且僅限該舊金鑰的輪替仍在進行（其 `successorKeyId` 指向本金鑰）。另一把套用相同的理由、操作者與暫停層級，各自產生一筆 `KeySuspended` 事件與稽核記錄；不能暫停者（終態、`Locked`、已是資安暫停等）略過，不算失敗。兩把在同一次存檔，任一把有並行衝突則整個請求回 409 `CONFLICT`。回應的 `pairedKeyId` 是實際一併暫停的另一把，沒有則為 `null`。指定金鑰本身的檢查與錯誤碼不變。恢復不連動，仍逐把恢復。

#### 3.2.6 POST /tenants/{tenantId}/keys/{keyId}/resume — 恢復金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, TenantAdmin, PlatformAdmin |
| Command | C6: ResumeKey |

**Response `200 OK`：**

```json
{
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "lifecycleStatus": "Active",
  "resumedBy": "user-admin-001"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰不存在 |
| FORBIDDEN | 403 | 操作者 role 非 SecurityAdmin／TenantAdmin（權限不足） |
| INVALID_STATE_TRANSITION | 409 | 金鑰狀態非 Suspended |
| RESUME_REQUIRES_SECURITY_ADMIN | 403 | 暫停由資安層級下達（§3.2.5），而操作者不是 SecurityAdmin／PlatformAdmin；狀態檢查先於本項 |

---

#### 3.2.7 POST /tenants/{tenantId}/keys/{keyId}/unlock — 解鎖金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, PlatformAdmin |
| Command | C4: UnlockKey |

> 僅 SecurityAdmin 可解鎖。Locked 狀態僅由系統（Monitoring）觸發，解鎖是人工確認安全後的操作。

**Response `200 OK`：**

```json
{
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "lifecycleStatus": "Active",
  "unlockedBy": "security-admin-001"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰不存在 |
| FORBIDDEN | 403 | 操作者 role 非 SecurityAdmin（權限不足） |
| INVALID_STATE_TRANSITION | 409 | 金鑰狀態非 Locked |

---

#### 3.2.8 POST /tenants/{tenantId}/keys/{keyId}/revoke — 撤銷金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, TenantAdmin, PlatformAdmin |
| Command | C7: RevokeKey |

**Request Body：**

```json
{
  "reason": "Key leaked in public repository"
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `reason` | String | 是 | 撤銷原因（INV-7） |

**Response `200 OK`：**

```json
{
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "previousStatus": "Active",
  "lifecycleStatus": "Revoked",
  "revokedBy": "security-admin-001",
  "reason": "Key leaked in public repository"
}
```

> 撤銷可從 Active / Rotating / Locked / Suspended 任何非終態觸發（見狀態機 T4, T6, T9, T12）。

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰不存在 |
| VALIDATION_ERROR | 400 | `reason` 為空（INV-7） |
| KEY_IN_TERMINAL_STATE | 409 | 金鑰已為 Expired 或 Revoked |

---

#### 3.2.9 POST /internal/security/leaked-keys — Secret Scanner 批次撤銷洩漏金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | 內部端點（Secret Scanner 服務對服務呼叫，不對外暴露）；JWT 認證＋role policy 限 `LeakReporter`（過渡期含 `System`；匿名 401、其他角色 403），mTLS／Internal Service Token 依 ADR-024 後置 |
| Command | C7: RevokeKey（逐鍵語意相同，批次觸發） |

**Request Body：**

```json
{
  "prefix": "apk_acme_prod",
  "apiKey": "apk_acme_prod_0123456789abcdef0123456789abcdef01234567_1a2b"
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `prefix` | String? | 二擇一 | Secret Scanner 於公開儲存庫偵測到的金鑰 prefix；不帶 `tenantId`（全域掃描，Scanner 通報時不知租戶） |
| `apiKey` | String? | 二擇一 | 完整金鑰。有值時忽略 `prefix`，以雜湊精確撤銷那一把；不寫入日誌、事件與回應 |

金鑰 prefix 為 `apk_{租戶段}_{環境}`。租戶段取 tenantId 去除非英數字、轉小寫後的前 12 碼（不足則全取）；舊金鑰的 4 碼租戶段照常可用。

完整金鑰為 `{prefix}_{40 個十六進位字元}_{4 碼校驗}`（隨機段 160 bits）。secret scanner 用的正規式：`apk_[a-z0-9]{0,12}_[a-z]{1,4}_[0-9a-f]{40}_[0-9a-f]{4}`。隨機段由 32 字元加長到 40 字元時不保留舊格式：加長前發出的金鑰一律回 `KEY_FORMAT_INVALID`，需重新建立。

**Response `200 OK`：**

```json
{
  "revokedKeys": [
    {
      "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
      "lifecycleStatus": "Revoked"
    }
  ]
}
```

> 對所有符合該 prefix 的非終態金鑰（design-doc.md §6.4.2）逐鍵套用與 §3.2.8 相同的撤銷語意（reason 固定為 `"Key leaked in public repository"`），並追發 `KeyLeakNotificationRequested` 通知事件（受眾：Security Admin、Consumer）。無匹配金鑰時回傳空陣列，非錯誤。以 prefix 比對且該 prefix 的金鑰（含已撤銷、已過期者）分屬超過一個租戶時，不撤銷任何金鑰，並以 Critical 等級通知 Security Admin；需以 `apiKey` 重送或人工處理。

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| VALIDATION_ERROR | 400 | `prefix` 與 `apiKey` 皆缺，或 `apiKey` 格式不合法 |
| LEAKED_PREFIX_AMBIGUOUS | 409 | `prefix` 命中多個租戶 |

---

#### 3.2.10 POST /internal/keys/{keyId}/lock — Monitoring 異常偵測自動鎖定金鑰

| 項目 | 值 |
|:-----|:---|
| Authorization | 內部端點（Monitoring 服務對服務呼叫 I6，不對外暴露）；現階段 JWT 認證＋role policy 限 `KeyLocker`（過渡期含 `System`），mTLS／Internal Service Token 依 ADR-024 後置 |
| Command | C3: LockKey（I6，系統唯一跨 BC 同步呼叫） |

**Request Body：**（integration spec §4.6 I6 Input；keyId 走路徑參數）

```json
{
  "tenantId": "tenant-A",
  "ruleId": "impossible-travel",
  "severity": "HIGH",
  "reason": "異地同時存取",
  "detectedAt": "2026-07-12T08:00:00Z",
  "evidence": { "sourceIps": ["203.0.113.9", "198.51.100.7"], "distanceKm": 8000, "windowMinutes": 5 }
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `tenantId` | String | 是 | 租戶 ID（隔離驗證） |
| `ruleId` | String | 是 | 觸發的 DetectionRule 識別碼，最長 200 字元 |
| `severity` | String | 是 | 異常嚴重等級（透傳，本端點不驗證） |
| `reason` | String | 是 | 鎖定原因描述 |
| `detectedAt` | Timestamp | 是 | 異常偵測時間（透傳） |
| `evidence` | Object | 是 | 觸發證據（異常 IP、流量數據等，自由形狀，原樣進 KeyLocked 事件） |

**Response `200 OK`：**（integration spec §4.6 I6 Output）

```json
{
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "previousStatus": "Active",
  "lockedAt": "2026-07-12T08:00:01Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| `VALIDATION_ERROR` | 400 | 缺 `tenantId`／`ruleId`／`reason`／`evidence`，或超過長度上限；在查詢金鑰之前檢查 |
| `NOT_FOUND` | 404 | 金鑰不存在（tenantId＋keyId 定位失敗） |
| `INVALID_STATE_TRANSITION` | 409 | 金鑰狀態非 Active（I6 §4.6 細分碼 KEY_IN_TERMINAL_STATE／KEY_ALREADY_LOCKED／KEY_ALREADY_SUSPENDED 收斂為單一碼，對齊場景語料；細分需求出現時再分化） |
| `KEY_ROTATING` | 409 | 金鑰為 Rotating：不鎖定、狀態不變，舊金鑰在寬限期內仍有效，需人工撤銷 |
| `FORBIDDEN` | 403 | `KeyLocker`／`System` 以外的角色呼叫（endpoint role policy；§2.2 通用碼，403 body 由 ProblemAuthorizationResultHandler 產生） |

---

#### 3.2.11 GET /scopes — 列出可指派的 scope

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin, TenantAdmin, Consumer |

**Response `200 OK`：** 依名稱排序（ordinal），不分頁。只列已核可（`Approved`）者。TenantAdmin、Consumer 只看得到無擁有者的 scope 與自己租戶團隊擁有的 scope；PlatformAdmin、SecurityAdmin 看全部。

```json
{ "data": [ { "name": "orders:read", "requiresSignature": false },
            { "name": "pii:read", "requiresSignature": true } ] }
```

#### 3.2.12 金鑰通知（背景工作）

每小時一輪（`BackgroundJobs:KeyNoticeInterval`），同一時間只有一個副本執行。走既有通知管道；送出失敗的下一輪再試（可能重送，不會漏送），送達後記在資料庫，重啟或換副本不重送。通知只含金鑰名稱、`keyId`、Consumer 與日期，不含金鑰內容。

沒有能送到人的通知管道（未設 `Notifications:WebhookUrl`）時，本節的通知與自動暫停整輪不執行，也不記任何「已通知」；只偵測遙測中斷。設定之後照常通知，自動暫停的 14 天從通知真正送達起算。

**即將到期**（平台設定 `keyExpiryNoticeDays`＝N，0 關閉）

- 對象：未終結（不是 `Revoked`、`Expired`）且沒有後繼金鑰、尚未過期的金鑰。
- 到期前 N 天通知一次；N 大於 7 時，到期前 7 天再通知一次。第一次發現時已不足 7 天的只通知一次。
- 每個租戶每輪合併成一則：`tenantId` 為該租戶，`data` 含 `type`＝`KEY_EXPIRING`、`severity`、`keyCount`、`recipientRole`＝`TenantAdmin`；內文列出最多 20 把（依到期日近者優先）。每輪全平台最多處理 1,000 把，其餘下一輪。
- 快到期要建立新金鑰再換過去：**輪替沿用原到期日，不會延長效期**。

**久未使用**（`unusedKeyNoticeDays`＝D，0 關閉，同時也不自動暫停）

- 對象：`Active` 且所屬租戶不是暫停中的金鑰。最後使用時間（從未用過算建立時間）與最近一次恢復（resume、unlock）都在 D 天以前。
- 每次閒置只通知一次；之後有使用或被恢復，重新起算。`data.type`＝`KEY_UNUSED`，合併方式與清單上限同上。
- `suspendUnusedKeys` 為 true 時，通知送達 14 天後仍未使用就由系統暫停：一般層級（`suspendedBySecurity`＝false，TenantAdmin 可恢復），稽核 `KEY_SUSPENDED` 的執行者為系統並附原因。只有內文已預告會自動暫停的通知才起算 14 天：開關打開後，先前只收到一般通知的金鑰會再收到一次有預告的通知，從那次起算。
- 過去 24 小時全平台沒有任何使用紀錄更新時（多半是遙測中斷），該輪不暫停並記 Warning。
- 中斷結束後 14 天內也不暫停。每一輪都偵測並保存最近一次中斷（不論開關與有沒有待暫停的金鑰，跨副本與重啟有效）：使用紀錄靜默超過 24 小時，或本工作距上一輪超過 24 小時（整個服務停機）。從來沒有任何使用紀錄的環境不記中斷。
- 暫停後通知該租戶，`data.type`＝`KEY_SUSPENDED_UNUSED`、`severity`＝`High`，合併方式同上，內文說明原因與如何恢復。通知失敗不影響暫停，下一輪再送；送出前已恢復的不通知。

---

#### 3.2.13 GET /admin/pepper-usage — 還有多少金鑰停在舊的 pepper

| 項目 | 值 |
|:-----|:---|
| Authorization | `PlatformAdmin`、`SecurityAdmin` |

金鑰雜湊用的 pepper 可以更換：`ApiKeyHashing:Pepper` 是目前的，`ApiKeyHashing:PreviousPepper`（選填）是上一個。新金鑰一律用目前的；驗證與洩漏通報先用目前的查，查不到且設有上一個才再查一次（該期間無效金鑰與舊金鑰各多一次查詢）。沒有原文就算不出新雜湊，舊金鑰不會自動轉換：持有者要輪替或重新建立金鑰，之後才能移除 `PreviousPepper`。移除後仍停在舊 pepper 的金鑰一律回 `KEY_NOT_FOUND`。

**Response `200 OK`：**

```json
{
  "previousPepperConfigured": true,
  "keysNotOnCurrentPepper": 3,
  "tenants": [{ "tenantId": "acme", "keys": 3 }]
}
```

只計算仍可使用（未撤銷、未到期）的 Bearer 金鑰；簽章金鑰不使用 pepper。`keysNotOnCurrentPepper` 為 0 即可移除上一個 pepper。

---

### 3.3 Access Policy

> **BC 對照**：[Access Policy Detailed Design](../detailed-design/access-policy.md)
> **整合關係**：I2（KL Partnership，同一交易建立）、I5（發布事件至 Audit）、I7（投影至 Validation Model）
>
> **不暴露的 Command**：C1 CreatePolicy（由 KL 交易內觸發 I2）
>
> Policy 透過 `keyId` 定位，反映 1:1 關係。Consumer 思考模式是「我這把金鑰的策略」而非「policyId XXX」。

---

#### 3.3.1 GET /tenants/{tenantId}/keys/{keyId}/policy — 查詢金鑰的存取策略

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, Consumer（限自身金鑰）, PlatformAdmin, SecurityAdmin |

**Response `200 OK`：**

```json
{
  "policyId": "d4e5f6a7-b8c9-0123-4567-890abcdef012",
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "ipAllowlist": [
    "192.168.1.0/24",
    "10.0.0.0/8"
  ],
  "rateLimitConfig": {
    "quotaLimit": 10000,
    "quotaPeriod": "PT1H",
    "rateLimit": 100,
    "burstLimit": 150
  }
}
```

> `ipAllowlist` 為空陣列表示不限制來源 IP（預設開放）。
> `rateLimitConfig` 的系統預設值（建立金鑰時套用）：`quotaLimit` 10000、`quotaPeriod` `PT1H`、`rateLimit` 100、`burstLimit` 150。

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰或策略不存在 |

---

#### 3.3.2 PUT /tenants/{tenantId}/keys/{keyId}/policy/ip-allowlist — 更新 IP 白名單

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, Consumer（限自身金鑰）, PlatformAdmin |
| Command | C2: UpdateIpAllowlist |

**Request Body：**

```json
{
  "ipAllowlist": ["192.168.1.0/24", "10.0.0.0/8"]
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `ipAllowlist` | String[] | 是 | CIDR 格式。空陣列 = 移除所有限制（回到預設開放） |

> Full replacement — 傳入的列表完整取代現有白名單。

**Response `200 OK`：**

```json
{
  "policyId": "d4e5f6a7-b8c9-0123-4567-890abcdef012",
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "ipAllowlist": ["192.168.1.0/24", "10.0.0.0/8"]
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰或策略不存在 |
| VALIDATION_ERROR | 400 | CIDR 格式不合法 |
| WILDCARD_CIDR_FORBIDDEN | 422 | 包含 `0.0.0.0/0` 或 `::/0`（INV-3） |
| KEY_IN_TERMINAL_STATE | 409 | 關聯金鑰已為 Expired / Revoked（INV-2） |

---

#### 3.3.3 PUT /tenants/{tenantId}/keys/{keyId}/policy/rate-limit — 更新速率限制

| 項目 | 值 |
|:-----|:---|
| Authorization | TenantAdmin, Consumer（限自身金鑰）, PlatformAdmin |
| Command | C3: UpdateRateLimit |

**Request Body：**

```json
{
  "quotaLimit": 50000,
  "quotaPeriod": "PT1H",
  "rateLimit": 200,
  "burstLimit": 300
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `quotaLimit` | Integer | 是 | 週期內總請求次數上限，必須 > 0 |
| `quotaPeriod` | Duration | 是 | 配額週期，限 `PT1M` / `PT1H` / `P1D` / `P1M` |
| `rateLimit` | Integer | 是 | 瞬時 RPS 上限，必須 > 0 |
| `burstLimit` | Integer | 是 | 突發容忍量，必須 ≥ `rateLimit`（INV-4） |

> Full replacement — 所有欄位皆須提供。

**Response `200 OK`：**

```json
{
  "policyId": "d4e5f6a7-b8c9-0123-4567-890abcdef012",
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "rateLimitConfig": {
    "quotaLimit": 50000,
    "quotaPeriod": "PT1H",
    "rateLimit": 200,
    "burstLimit": 300
  }
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | 金鑰或策略不存在 |
| VALIDATION_ERROR | 400 | 欄位驗證失敗（quotaLimit ≤ 0、quotaPeriod 不在允許值等） |
| BURST_LIMIT_INVALID | 422 | `burstLimit` < `rateLimit`（INV-4） |
| KEY_IN_TERMINAL_STATE | 409 | 關聯金鑰已為 Expired / Revoked（INV-2） |

---

### 3.4 Monitoring & Detection

> **BC 對照**：[Monitoring & Detection Detailed Design](../detailed-design/monitoring-detection.md)
> **整合關係**：I4（訂閱 KL 事件）、I6（同步呼叫 KL LockKey）、I8（接收 Validation Layer 遙測）、I9（發布事件至 Audit）
>
> **混合作用域**：DetectionRule 是平台級 Global 資源（`/admin/`）；SecurityAlert 是 Tenant-scoped。

---

#### 3.4.1 POST /admin/detection-rules — 建立偵測規則

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, PlatformAdmin |
| Command | C1: CreateRule |

**Request Body：**

```json
{
  "name": "High Frequency Auth Failure",
  "condition": {
    "metric": "AUTH_FAILURE_COUNT",
    "window": "PT1M",
    "operator": "GT",
    "threshold": { "type": "static", "value": 50 }
  },
  "action": "Lock",
  "cooldown": "PT10M"
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `name` | String | 是 | 規則名稱，不可重複（INV-1） |
| `condition.metric` | String | 是 | `AUTH_FAILURE_COUNT` / `AUTH_FAILURE_RATE` / `REQUEST_RATE` / `GEO_DISTANCE` |
| `condition.window` | Duration | 是 | 偵測時間窗口 |
| `condition.operator` | String | 是 | `GT` / `GTE` |
| `condition.threshold` | Object | 是 | 靜態 `{ "type": "static", "value": N }` 或基線 `{ "type": "baseline", "multiplier": N, "baseline": "P95" }` |
| `action` | String | 是 | `Lock` / `Notify` |
| `cooldown` | Duration | 是 | 冷卻時間，防止重複觸發，必須 > 0 且不超過 30 天 |

**Response `201 Created`：**

```json
{
  "ruleId": "f1e2d3c4-b5a6-7890-1234-567890abcdef",
  "name": "High Frequency Auth Failure",
  "condition": { "..." : "..." },
  "action": "Lock",
  "cooldown": "PT10M",
  "isActive": true,
  "createdAt": "2024-01-15T14:00:00Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| VALIDATION_ERROR | 400 | 欄位驗證失敗 |
| RULE_NAME_DUPLICATE | 409 | `name` 已存在（INV-1） |

---

#### 3.4.2 GET /admin/detection-rules — 查詢偵測規則列表

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, PlatformAdmin |

**Query Parameters：**

| 參數 | 類型 | 說明 |
|:-----|:-----|:-----|
| `isActive` | Boolean? | 篩選啟用/停用 |
| `pageSize` | Integer? | 分頁大小 |
| `cursor` | String? | 分頁游標 |

**Response `200 OK`：**

```json
{
  "data": [
    {
      "ruleId": "f1e2d3c4-b5a6-7890-1234-567890abcdef",
      "name": "High Frequency Auth Failure",
      "condition": { "metric": "AUTH_FAILURE_COUNT", "..." : "..." },
      "action": "Lock",
      "cooldown": "PT10M",
      "isActive": true,
      "createdAt": "2024-01-15T14:00:00Z"
    }
  ],
  "pagination": { "nextCursor": null, "hasMore": false, "totalCount": 1 }
}
```

---

#### 3.4.3 PUT /admin/detection-rules/{ruleId} — 更新偵測規則

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, PlatformAdmin |
| Command | C2: UpdateRule |

**Request Body：**

```json
{
  "condition": {
    "metric": "AUTH_FAILURE_COUNT",
    "window": "PT5M",
    "operator": "GT",
    "threshold": { "type": "static", "value": 100 }
  },
  "action": "Lock",
  "cooldown": "PT15M"
}
```

> 部分更新：`condition`／`action`／`cooldown` 至少提供一項，未提供者保持原值（`condition` 為整體替換；`name` 不可變更）。

**Response `200 OK`：**

```json
{
  "ruleId": "f1e2d3c4-b5a6-7890-1234-567890abcdef",
  "name": "High Frequency Auth Failure",
  "condition": { "..." : "..." },
  "action": "Lock",
  "cooldown": "PT15M",
  "isActive": true
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Rule 不存在 |
| VALIDATION_ERROR | 400 | 未提供任何欄位、condition 結構不合法、action 不支援、cooldown ≤ 0 或超過 30 天 |

---

#### 3.4.4 POST /admin/detection-rules/{ruleId}/toggle — 啟用/停用規則

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, PlatformAdmin |
| Command | C3: ToggleRule |

**Request Body：**

```json
{
  "isActive": false
}
```

**Response `200 OK`：**

```json
{
  "ruleId": "f1e2d3c4-b5a6-7890-1234-567890abcdef",
  "name": "High Frequency Auth Failure",
  "isActive": false
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Rule 不存在 |

---

#### 3.4.5 GET /tenants/{tenantId}/alerts — 查詢安全警報列表

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, TenantAdmin, PlatformAdmin |

**Query Parameters：**

| 參數 | 類型 | 說明 |
|:-----|:-----|:-----|
| `status` | String? | `Open` / `Acknowledged` / `Resolved` |
| `severity` | String? | `Low` / `Medium` / `High` / `Critical` |
| `keyId` | UUID? | 篩選特定金鑰的警報 |
| `pageSize` | Integer? | 分頁大小 |
| `cursor` | String? | 分頁游標 |

**Response `200 OK`：**

```json
{
  "data": [
    {
      "alertId": "c1d2e3f4-a5b6-7890-cdef-1234567890ab",
      "tenantId": "550e8400-e29b-41d4-a716-446655440000",
      "ruleId": "f1e2d3c4-b5a6-7890-1234-567890abcdef",
      "ruleName": "High Frequency Auth Failure",
      "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
      "severity": "High",
      "status": "Open",
      "detectedAt": "2024-01-20T09:15:00Z",
      "details": {
        "metric": "AUTH_FAILURE_COUNT",
        "threshold": 50,
        "actual": 87,
        "window": "PT1M"
      }
    }
  ],
  "pagination": { "nextCursor": null, "hasMore": false, "totalCount": 1 }
}
```

---

#### 3.4.6 POST /tenants/{tenantId}/alerts/{alertId}/acknowledge — 確認警報

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, PlatformAdmin |
| Command | C4: AcknowledgeAlert |

**Response `200 OK`：**

```json
{
  "alertId": "c1d2e3f4-a5b6-7890-cdef-1234567890ab",
  "status": "Acknowledged",
  "acknowledgedBy": "security-admin-001",
  "acknowledgedAt": "2024-01-20T09:30:00Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Alert 不存在 |
| INVALID_STATE_TRANSITION | 409 | status 非 Open（INV-2） |

---

#### 3.4.7 POST /tenants/{tenantId}/alerts/{alertId}/resolve — 解決警報

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, PlatformAdmin |
| Command | C5: ResolveAlert |

**Request Body：**

```json
{
  "resolution": "False positive - traffic spike from deployment"
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `resolution` | String | 是 | 解決說明，最長 1000 字元 |

**Response `200 OK`：**

```json
{
  "alertId": "c1d2e3f4-a5b6-7890-cdef-1234567890ab",
  "status": "Resolved",
  "resolvedBy": "security-admin-001",
  "resolution": "False positive - traffic spike from deployment",
  "resolvedAt": "2024-01-20T10:00:00Z"
}
```

**Errors：**

| errorCode | HTTP | 條件 |
|:----------|:-----|:-----|
| NOT_FOUND | 404 | Alert 不存在 |
| VALIDATION_ERROR | 400 | `resolution` 為空或超過 1000 字元 |
| INVALID_STATE_TRANSITION | 409 | status 已為 Resolved（INV-2） |

### 3.5 Audit & Compliance

> **BC 對照**：[Audit & Compliance Detailed Design](../detailed-design/audit-compliance.md)
> **整合關係**：I3 + I5 + I9（訂閱所有 BC 的 Domain Events）
>
> Audit BC 無用戶命令介面，僅透過事件訂閱寫入。對外僅提供查詢。

---

#### 3.5.1 GET /tenants/{tenantId}/audit-logs — 搜尋審計日誌

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, TenantAdmin, PlatformAdmin |
| Query | SearchAuditLogs |

**Query Parameters：**

| 參數 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `timeFrom` | Timestamp? | 否 | 起始時間 |
| `timeTo` | Timestamp? | 否 | 結束時間 |
| `actor` | String? | 否 | 執行者 ID |
| `action` | String? | 否 | 操作類型（`KEY_CREATED` / `KEY_REVOKED` / `POLICY_UPDATED` 等） |
| `resourceType` | String? | 否 | `ApiKey` / `AccessPolicy` / `SecurityAlert` / `Team` / `AccessGrant` |
| `resourceId` | UUID? | 否 | 特定資源 ID |
| `pageSize` | Integer? | 否 | 每頁筆數（上限 100） |
| `cursor` | String? | 否 | 分頁游標 |

**Response `200 OK`：**

```json
{
  "data": [
    {
      "eventId": "e1f2a3b4-c5d6-7890-ef12-34567890abcd",
      "tenantId": "550e8400-e29b-41d4-a716-446655440000",
      "actor": { "type": "User", "id": "user-admin-001", "name": "James Wang" },
      "action": "KEY_REVOKED",
      "resourceType": "ApiKey",
      "resourceId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
      "snapshotBefore": { "status": "Active" },
      "snapshotAfter": { "status": "Revoked" },
      "reason": "Key leaked in public repository",
      "context": {
        "sourceIp": "203.0.113.42",
        "userAgent": "Mozilla/5.0",
        "requestId": "req-abc-123"
      },
      "correlationId": "corr-xyz-789",
      "occurredAt": "2024-01-20T08:30:00Z"
    }
  ],
  "pagination": {
    "nextCursor": "eyJvY2N1cnJlZEF0IjoiMjAyNC0wMS0yMFQwODoyOTowMFoifQ==",
    "hasMore": true,
    "totalCount": 1250
  }
}
```

---

#### 3.5.2 POST /tenants/{tenantId}/audit-logs/export — 匹次匯出審計日誌

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, TenantAdmin, PlatformAdmin |
| Query | ExportAuditLogs |

**Request Body：**

```json
{
  "timeFrom": "2024-01-01T00:00:00Z",
  "timeTo": "2024-01-31T23:59:59Z",
  "format": "JSON"
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `timeFrom` | Timestamp | 是 | 起始時間 |
| `timeTo` | Timestamp | 是 | 結束時間 |
| `format` | String | 是 | `JSON` 或 `CSV` |

**Response `202 Accepted`：**

```json
{
  "exportId": "exp-a1b2c3d4-e5f6-7890",
  "status": "Processing",
  "estimatedCompletionAt": "2024-01-21T10:05:00Z"
}
```

> 非同步任務，完成後透過通知系統提供下載連結。

`timeFrom`、`timeTo`、`format` 缺漏或不合法，以及 `timeFrom` 晚於 `timeTo`，回 `400 VALIDATION_ERROR`。

每租戶同時最多 3 個 `Processing` 工作，超過回 `409 EXPORT_LIMIT_EXCEEDED`。背景處理每輪各租戶先各處理一筆，再處理下一筆。

---

#### 3.5.3 GET /tenants/{tenantId}/audit-logs/exports/{exportId} — 取得匯出結果

| 項目 | 值 |
|:-----|:---|
| Authorization | SecurityAdmin, TenantAdmin, PlatformAdmin |
| Query | ExportAuditLogs（下載） |

**Response `200 OK`**（處理中）：

```json
{
  "exportId": "exp-a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "status": "Processing",
  "estimatedCompletionAt": "2024-01-21T10:05:00Z"
}
```

**Response `200 OK`**（完成）：直接回傳檔案（`Content-Disposition: attachment`）。

- `JSON`（`application/json`）：§3.5.1 `data` 元素組成的陣列，依 `occurredAt` 由舊到新。
- `CSV`（`text/csv`）：首列欄名；值一律加引號並以兩個引號跳脫；以 `=`、`+`、`-`、`@`、Tab、CR 開頭的值前置單引號，避免試算表當公式執行。

**Response `200 OK`**（失敗）：同一工作連續失敗 3 次，或筆數超過單次上限 100,000 筆（需縮小時間範圍）。

```json
{
  "exportId": "exp-a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "status": "Failed",
  "failureReason": "The export exceeds 100000 entries; narrow the time range."
}
```

**Response `200 OK`**（已過期）：匯出內容保留 7 天，之後由清理工作刪除，只回 `exportId` 與 `"status": "Expired"`。

匯出不存在或屬於其他租戶時回 `404 NOT_FOUND`。

---

### 3.6 Team Access

> **BC 對照**：[Team Access Detailed Design](../detailed-design/team-access.md)；裁決依據 ADR-027、ADR-035。
>
> 路徑皆以 `/api/v1/tenants/{tenantId}` 為前綴。「團隊管理者」＝操作者的 `sub` 在該團隊名單內，由 Handler 判定；不符回 403 `FORBIDDEN`。

| 端點 | 角色 policy | 追加條件 |
|:--|:--|:--|
| POST /teams | TenantAdmin, PlatformAdmin | — |
| GET /teams、GET /teams/{teamId} | TenantAdmin, Consumer, PlatformAdmin, SecurityAdmin | 欄位依可見性 |
| PUT /teams/{teamId}/admins | TenantAdmin, PlatformAdmin | — |
| POST /teams/{teamId}/scopes | TenantAdmin, Consumer, PlatformAdmin | 該團隊管理者 |
| GET /teams/{teamId}/scopes | TenantAdmin, Consumer, PlatformAdmin, SecurityAdmin | — |
| POST /teams/{teamId}/access-requests | TenantAdmin, Consumer, PlatformAdmin | `teamId` 是使用方，限其管理者 |
| GET /access-grants、GET /access-grants/{grantId} | TenantAdmin, Consumer, PlatformAdmin, SecurityAdmin | Consumer 只看得到相關團隊者 |
| POST /access-grants/{grantId}/approve、reject、approve-amendment、reject-amendment | TenantAdmin, Consumer, PlatformAdmin | 提供方團隊管理者 |
| POST /access-grants/{grantId}/amend | TenantAdmin, Consumer, PlatformAdmin | 使用方團隊管理者 |
| POST /access-grants/{grantId}/revoke | TenantAdmin, Consumer, PlatformAdmin, SecurityAdmin | 提供方團隊管理者、SecurityAdmin 或 PlatformAdmin |

平台端點（不在租戶前綴下）：

| 端點 | 角色 policy |
|:--|:--|
| GET /api/v1/admin/scopes | PlatformAdmin, SecurityAdmin |
| POST /api/v1/admin/scopes/{scope}/approve、reject | PlatformAdmin |
| PUT /api/v1/admin/scopes/{scope}/owner | PlatformAdmin |

#### Request Body

| 端點 | Body |
|:--|:--|
| POST /teams | `{ "name", "consumerId", "adminSubjects": [] }` |
| PUT /teams/{teamId}/admins | `{ "adminSubjects": [] }` |
| POST /teams/{teamId}/scopes | `{ "name": "orders:read" }` |
| PUT /admin/scopes/{scope}/owner | `{ "teamId": "…" \| null, "force": false }`（`teamId` 必須出現；`null` 為收回成無主） |
| POST /admin/scopes/{scope}/reject | `{ "reason" }` |
| POST /admin/scopes/{scope}/approve | 無 |
| POST /teams/{teamId}/access-requests | `{ "providerTeamId", "scopes": [], "justification" }` |
| amend | `{ "scopes": [] }`（新的完整集合） |
| reject、reject-amendment、revoke | `{ "reason" }` |
| approve、approve-amendment | 無 |

#### Response

團隊（POST 201、GET 200、PUT 200）。看不到的欄位為 `null`：

```json
{ "teamId": "…", "tenantId": "…", "name": "payments", "consumerId": "…",
  "adminSubjects": ["alice"], "isAdmin": true, "createdAt": "…" }
```

授權（申請 201，其餘 200）：

```json
{ "grantId": "…", "tenantId": "…",
  "providerTeamId": "…", "providerTeamName": "payments",
  "consumerTeamId": "…", "consumerTeamName": "orders", "consumerId": "…",
  "scopes": ["payments:read"], "pendingScopes": null,
  "status": "Requested", "justification": "…", "decisionReason": null,
  "isProviderAdmin": false, "isConsumerAdmin": true,
  "createdAt": "…", "updatedAt": "…" }
```

`status` 為 `Requested`、`Active`、`Rejected`、`Revoked`。scope 登錄（201）、核可與指派（200）回 `{ "name", "ownerTeamId", "status" }`，拒絕回 204；`GET /teams/{teamId}/scopes` 回 `{ "data": [{ "name", "status", "requiresSignature" }] }`（ordinal 排序，不分頁）。
`GET /teams` 與 `GET /access-grants` 依 §2.3 分頁（新到舊）；後者可篩 `providerTeamId`、`consumerTeamId`、`status`。

#### scope 的核可與歸屬

- `status` 為 `Approved`、`Pending` 或 `Disabled`。團隊註冊者為 `Pending`，核可前不可用於金鑰（`SCOPE_NOT_FOUND`）與授權（`SCOPE_NOT_OWNED_BY_PROVIDER`），不出現在 `GET /api/v1/scopes`。
- 收回擁有權（`teamId: null`）使 scope 成為 `Disabled`、無擁有者：不能用於新建或輪替金鑰（`SCOPE_NOT_FOUND`），不出現在 `GET /api/v1/scopes`；既有金鑰仍可驗證。有非終態金鑰持有它且未帶 `force: true` 時回 `SCOPE_IN_USE`（`affectedKeys`、`affectedTenants`）。`Disabled` 可再指派團隊（回 `Approved`），或由 PlatformAdmin 以 approve 開放給所有租戶（`Approved`、無擁有者）。設定檔同步不改變它。
- `GET /api/v1/admin/scopes` 查詢參數：`status`、`owned`（`true`／`false`）、`name`（部分符合，不分大小寫）、`pageSize`、`cursor`。依名稱遞增分頁（§2.3）。元素：

```json
{ "name": "orders:read", "status": "Pending", "ownerTeamId": "…", "ownerTeamName": "orders",
  "ownerTenantId": "…", "createdAt": "…", "requiresSignature": true }
```

無主者三個 `owner*` 欄位為 `null`；設定檔登錄與升級前的列 `createdAt` 為 `null`。

- approve 只適用 `Pending`、`Disabled`，reject 只適用 `Pending`，否則 `INVALID_STATE_TRANSITION`。reject 刪除該列，名稱可再註冊。
- approve 的 body 可省略或帶 `{ "requiresSignature": false }`。`Pending` 省略即需要簽章（ADR-037 §2）；`Disabled` 省略則沿用原設定。
- `PUT /api/v1/admin/scopes/{scope}/signature-requirement`（PlatformAdmin），body `{ "required": true, "force": false }`，回 `{ "name", "requiresSignature" }`。適用 `Approved`、`Disabled`。開啟時有非終態 `Bearer` 金鑰持有該 scope 且未帶 `force`，回 409 `SCOPE_IN_USE`，problem 另含 `affectedKeys`、`affectedTenants`。稽核動作 `SCOPE_SIGNATURE_REQUIREMENT_CHANGED`；無擁有者的 scope 記在保留租戶 `platform`。
- 變更擁有者：`Pending` scope 回 `INVALID_STATE_TRANSITION`；指定目前的擁有者為無操作；對無主且 `Approved` 的 scope 帶 `teamId: null` 即停用它。轉移或收回時仍有 Active 授權包含該 scope，回 `SCOPE_IN_ACTIVE_GRANT`（`force` 不能略過，須先修改或收回授權）。指派或轉移會使其他租戶、或同租戶其他 Consumer 的非終態金鑰無法照原樣輪替時，未帶 `force: true` 回 `SCOPE_IN_USE`，problem 另含 `affectedKeys`、`affectedTenants`（只有數量）。
- 稽核動作 `SCOPE_APPROVED`、`SCOPE_REJECTED`、`SCOPE_OWNER_CHANGED`（resourceType `Scope`）。事件歸屬擁有團隊的租戶；收回為無主時歸原擁有者的租戶。`SCOPE_APPROVED` 的 after 含 `requiresSignature`（核可者的決定，ADR-037 §2）。`Disabled` 的重新開放同樣記 `SCOPE_APPROVED`（before 為 `Disabled`，租戶 `platform`）。停用無主的 scope 記 `SCOPE_DISABLED`（租戶 `platform`）。

#### 金鑰端點的變動

- 建立金鑰與輪替的 body 增加可選 `grantId`；輪替未給時沿用原金鑰的。
- 金鑰要求的 scope 只要有一個屬於別的團隊，就必須帶 `grantId`，且所有 scope 都在該授權內。
- 金鑰列表、搜尋與詳情回應增加 `grantId`（無授權為 `null`）。
- 收回授權只撤銷掛著該 `grantId` 的金鑰；沒有 `grantId` 的存量金鑰（例如 scope 指派擁有者之前發出的）不受影響，仍可通過驗證，下次輪替時才依當下規則檢查。查詢方式見 `docs/operations.md`「資安處置：收回授權」。
- `GET /api/v1/scopes` 的元素是 `{ "name", "requiresSignature" }`（§3.2.11）。

#### Errors

| errorCode | HTTP | 條件 |
|:--|:--|:--|
| VALIDATION_ERROR:{detail} | 400 | 欄位缺漏或超過上限、名單為空、scope 名稱格式不符、向自己申請、原因未填 |
| FORBIDDEN | 403 | 不是該團隊管理者，或無權查看 |
| NOT_FOUND | 404 | 團隊、授權或 scope 不存在 |
| TENANT_NOT_FOUND／CONSUMER_NOT_FOUND | 404 | 註冊團隊時（I1） |
| TEAM_NAME_DUPLICATE | 409 | 團隊名稱重複 |
| TEAM_CONSUMER_ALREADY_LINKED | 409 | Consumer 已屬於某團隊 |
| SCOPE_NAME_DUPLICATE | 409 | scope 名稱已存在 |
| SCOPE_PENDING_LIMIT_EXCEEDED | 409 | 該租戶已有 50 個待核可的 scope；核可或拒絕後才能再註冊 |
| SCOPE_IN_USE | 409 | 變更擁有者會使既有金鑰無法照原樣輪替且未帶 `force` |
| SCOPE_IN_ACTIVE_GRANT | 409 | 轉移或收回時仍有 Active 授權包含該 scope |
| SCOPE_NOT_OWNED_BY_PROVIDER | 422 | 申請或核准的 scope 不是提供方已核可的 scope |
| ACCESS_GRANT_ALREADY_EXISTS | 409 | 該對團隊已有待審或生效授權 |
| INVALID_STATE_TRANSITION | 409 | 授權或 scope 狀態不允許此操作 |
| GRANT_NOT_FOUND | 422 | 建立或輪替金鑰時的授權不存在或不屬於該 Consumer |
| GRANT_NOT_ACTIVE | 409 | 授權未生效或已收回 |
| SCOPE_NOT_GRANTED | 422 | 需要授權而未帶，或 scope 超出授權 |

---

### 3.7 平台設定

| 端點 | 角色 |
|:--|:--|
| GET /api/v1/admin/settings | PlatformAdmin, SecurityAdmin |
| PUT /api/v1/admin/settings | PlatformAdmin |

```json
{ "maxGracePeriodDays": 7, "suspendedTenantBlocksKeys": true, "securityEventRetentionDays": 185, "auditRetentionDays": 1095,
  "managementRequestsPerMinute": 300, "heavyOperationsPerMinute": 30, "anonymousRequestsPerMinute": 60,
  "maxKeyValidityDaysProduction": 365, "maxKeyValidityDaysSandbox": 365, "keyExpiryNoticeDays": 30,
  "unusedKeyNoticeDays": 90, "suspendUnusedKeys": false,
  "version": "123", "updatedAt": null, "updatedBy": null }
```

| 欄位 | 預設 | 範圍 | 說明 |
|:--|:--|:--|:--|
| maxGracePeriodDays | 7 | 1–365 | 輪替寬限期上限（§3.2.4）；不影響已在輪替中的金鑰 |
| suspendedTenantBlocksKeys | true | — | 暫停中租戶的金鑰驗證失敗（§4.1 `TENANT_SUSPENDED`） |
| securityEventRetentionDays | 185 | 7–365 | 安全事件保留天數；已結案的告警與已過期或失敗的稽核匯出工作沿用 |
| auditRetentionDays | 1095 | 365–3650 | 稽核紀錄保留天數，到期永久刪除（見下） |
| managementRequestsPerMinute | 300 | 60–10000 | 每個登入者每分鐘的管理 API 請求數（§2.8） |
| heavyOperationsPerMinute | 30 | 5–1000 | 每個登入者每分鐘的較重操作數（§2.8） |
| anonymousRequestsPerMinute | 60 | 10–10000 | 每個來源每分鐘沒有有效權杖的請求數（§2.8） |
| maxKeyValidityDaysProduction | 365 | 1–365 | 新建 Production 金鑰的最長效期；不影響既有金鑰與輪替（新金鑰沿用原到期日） |
| maxKeyValidityDaysSandbox | 365 | 1–365 | 同上，Sandbox |
| keyExpiryNoticeDays | 30 | 0–90 | 金鑰到期前幾天通知租戶；0 關閉 |
| unusedKeyNoticeDays | 90 | 0 或 7–365 | 金鑰多久沒用就通知租戶；0 關閉（此時也不自動暫停） |
| suspendUnusedKeys | false | 布林 | 通知後 14 天仍沒用就自動暫停 |

PUT 整份取代，body 為上表各欄與 `version`，回傳更新後的設定。缺欄或超出範圍回 400 `VALIDATION_ERROR:settings_invalid`；`version` 不是目前值回 409 `CONFLICT`。尚未儲存過時 `version` 為 `"0"`。值沒有改變時不寫入、不產生稽核。
變更產生稽核動作 `PLATFORM_SETTINGS_CHANGED`（租戶 `platform`，before／after 為上表各設定值）。

`auditRetentionDays` 改小時，body 要多帶 `"confirmAuditDeletion": true`（其他情況忽略此欄）。沒帶就回 409 `AUDIT_RETENTION_SHORTENED`、什麼都不改，並附 `affectedAuditEntries`（早於新期限的稽核筆數，最多數到 100000）與 `affectedAuditEntriesCapped`（`true` 代表超過該數）。

到期的稽核由每日的資料保留工作分批刪除，截止時間取整到 UTC 日。每個截止時間有刪除時產生一筆 `AUDIT_PURGED`（租戶 `platform`，resourceType `AuditEntry`，actor 為 `System`，after 為 `cutoff` 與 `count`）。資料庫端只允許經由 `purge_audit_entries` 刪除至少 365 天前的紀錄。

成功縮短 `auditRetentionDays` 時另發一則通知（`tenantId`＝`platform`，`data.type`＝`AUDIT_RETENTION_SHORTENED`、`severity`＝`High`，含 `previousDays`、`newDays`、`changedBy`、`estimatedDeletions`（超過 100,000 為 `100000+`））；送不出去不影響設定。
保存清理工作另檢查稽核清除紀錄（`AUDIT_PURGED`）：截止時間超過目前保存期限允許的範圍（最近一次改動期限之後）時記 Error，並以 `AUDIT_PURGE_OUTSIDE_RETENTION`（`Critical`）通知一次。

#### GET /api/v1/key-policy — 建立金鑰時的限制

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin, TenantAdmin, Consumer（機器角色 403） |

```json
{ "maxValidityDays": { "production": 365, "sandbox": 365 } }
```

供沒有權限讀平台設定的角色在建立金鑰前顯示上限；不含其他設定。

---

### 3.8 安全事件

> 認證、授權與金鑰驗證的拒絕，跨租戶存取，以及管理介面登入。與 §3.5 稽核日誌分開：量大、可清除、依保留天數刪除。重複出現時的告警見 §3.9。

#### 3.8.1 GET /admin/security-events — 查詢安全事件

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin |

Query：`type`、`subject`、`sourceIp`、`tenantId`（比對 `tenantId` 或 `targetTenantId`）、`from`、`to`（比對 `firstSeenAt`）、`pageSize`（預設 20，上限 100）、`cursor`。新到舊；分頁沒有 `totalCount`。`type` 不認得回 `400 VALIDATION_ERROR:unknown_type`。

```json
{
  "data": [
    {
      "eventId": "0f0b6a0e-…", "type": "TOKEN_REJECTED", "reason": "expired", "count": 12,
      "firstSeenAt": "2024-01-21T10:00:01Z", "lastSeenAt": "2024-01-21T10:00:48Z",
      "sourceIp": "203.0.113.10", "subject": null, "role": null, "tenantId": null, "targetTenantId": null,
      "keyId": null, "method": "GET", "route": "/api/v1/tenants/{tenantId}/keys", "userAgent": "…"
    }
  ],
  "pagination": { "nextCursor": null, "hasMore": false }
}
```

| type | reason | 記錄時機 |
|:-----|:-------|:---------|
| `TOKEN_REJECTED` | `missing`、`expired`、`invalid_signature`、`invalid_claims`、`invalid`、`login_*`（§3.8.2）、`revoked`（§3.8.3）、`signed_out`（§3.8.4） | 401。無效 token 內的 `sub` 未經驗證，不記為 `subject`；`revoked`、`signed_out` 的權杖驗證過，帶 `subject` |
| `ROLE_DENIED` | — | 角色不足的 403。使用者帶 `tenantId` 而路由指向別的租戶時改記 `CROSS_TENANT_DENIED`（`tenant`），同一請求只記一筆 |
| `CROSS_TENANT_DENIED` | `tenant`、`consumer` | 跨租戶或跨 consumer 的 403 |
| `CROSS_TENANT_ACCESS` | — | PlatformAdmin、SecurityAdmin 存取 `/tenants/{tenantId}/…` |
| `API_KEY_REJECTED` | validate-key 的 errorCode | 已識別的金鑰帶 `keyId`、`tenantId`；`sourceIp` 取請求內容，以標準寫法記錄（IPv4-mapped IPv6 轉 IPv4、去掉 zone），不是 IP 位址的記為空 |
| `SIGNATURE_REJECTED` | `malformed`、`authority_not_allowed`、`unknown_key`、`outside_window`、`bad_signature` | 簽章驗過前的拒絕，不帶 `keyId` |
| `CONSOLE_LOGIN_SUCCEEDED` | — | §3.8.2 |
| `CONSOLE_LOGOUT` | — | §3.8.3 |
| `AUDIT_ACCESSED` | `audit`、`export`、`security_events` | 成功讀取審計日誌（§3.5.1）、取得匯出檔（§3.5.3，只查進度不記）、讀取安全事件。帶 `subject`；讀的是別的租戶時帶 `targetTenantId`。不計入任何告警 |
| `RATE_LIMITED` | `user`、`heavy`、`anonymous` | 429（§2.8）。帶 `sourceIp`（`anonymous` 的 IPv6 為所屬 /64 的起始位址）、已驗證的 `subject`、`route`（對不到端點時為空） |

同一分鐘內 `type`、`reason`、`sourceIp`、`subject`、`tenantId`、`targetTenantId`、`keyId`、`method`、`route` 相同者合併為一列累加 `count`。每個副本每分鐘每種 `type` 最多 500 個不同組合（已識別金鑰或已驗證使用者的事件另計 500），其餘併入 `reason`＝`overflow`、來源欄位為空的一列。`route` 是路由樣式；不記 token、金鑰、雜湊與請求內容。寫入為背景批次（每秒），高負載時可能丟棄（指標 `apikeymgmt.security_events.dropped`）。保留天數由平台設定 `securityEventRetentionDays` 決定（預設 185）。

#### 3.8.2 POST /console/sessions — 記錄管理介面登入

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin, TenantAdmin, Consumer（機器角色不可） |

無 body，回 `204`。管理介面登入時以使用者的 token 呼叫：成功記 `CONSOLE_LOGIN_SUCCEEDED`；token 無效走一般 401，記 `TOKEN_REJECTED`，`route` 即可看出是登入。沒有 token 可送的登入失敗，呼叫時不帶 `Authorization`、改帶 `X-Console-Login-Failure`（`state`、`expired`、`idp`、`role`、`size`、`rejected`），記為 `login_<值>`；其他值忽略。兩者可並存：管理介面自己拒絕的 token 帶 `rejected`，即使本 API 接受它也記為 `TOKEN_REJECTED`，不記成登入成功。

#### 3.8.3 DELETE /console/sessions — 登出

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin, TenantAdmin, Consumer（機器角色不可，403） |

無 body，回 `204`，記 `CONSOLE_LOGOUT`。本次請求的權杖從此不能用於任何管理端點（含再次登出與 §3.8.2），所有副本立即生效：回 `401 TOKEN_REVOKED`，記 `TOKEN_REJECTED`／`revoked`（不計入 `TOKEN_FORGERY`）。同一使用者的其他權杖不受影響。並行的多次登出各回 `204` 或 `401 TOKEN_REVOKED`。

- 只保存權杖 `header.payload` 的 SHA-256，不存權杖；簽章段改寫法不能繞過。保留到權杖的 `exp` 加時鐘容許值之後由背景工作刪除。
- 人為角色打到管理端點的每個請求查一次資料庫，不快取；查不到資料庫時請求失敗（`503`），不放行。查詢在限速之後，被限速的請求不查。機器角色不查；對稱金鑰模式下兼有人為與機器角色的權杖，打內部端點時也會查，登出後同樣回 `401 TOKEN_REVOKED`。

#### 3.8.4 POST /admin/users/sign-out — 強制登出

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin |

```json
{ "subject": "auth0|abc123", "reason": "筆電遺失" }
```

`subject` 是權杖的 `sub`（1–200 字元，區分大小寫，逐字比對），`reason` 必填（1–1000）。回 `200 { "subject", "revokedBefore" }`。缺欄或超長回 400 `VALIDATION_ERROR:subject_required`、`subject_too_long`、`reason_required`、`reason_too_long`。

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

| type | 名稱 | 計入的安全事件 | 分組（`targetKind`） | 嚴重度 | 預設（門檻／分鐘） |
|:-----|:-----|:---------------|:---------------------|:-------|:-------------------|
| `KEY_GUESSING` | 猜測金鑰 | `API_KEY_REJECTED`，reason 為 `KEY_NOT_FOUND`、`KEY_FORMAT_INVALID`、`overflow` | `SourceIp` | High | 50／5 |
| `TOKEN_FORGERY` | 偽造登入權杖 | `TOKEN_REJECTED`，reason 為 `invalid_signature`、`invalid_claims`、`invalid`、`overflow` | `SourceIp` | High | 20／5 |
| `CROSS_TENANT_ATTEMPT` | 嘗試跨租戶存取 | `CROSS_TENANT_DENIED`，reason 為 `tenant`、`overflow` | `Subject` | High | 1／5 |
| `REVOKED_KEY_USED` | 使用已撤銷的金鑰 | `API_KEY_REJECTED`，reason 為 `KEY_REVOKED` | `Key` | Medium | 10／60 |
| `REVOKED_TOKEN_USED` | 使用已登出的權杖 | `TOKEN_REJECTED`，reason 為 `revoked`、`signed_out` | `Subject` | High | 3／60 |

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

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin |

Query：`status`（`Open`、`Acknowledged`、`Resolved`）、`type`、`pageSize`、`cursor`。依 `raisedAt` 新到舊；分頁同 §2.3（含 `totalCount`）。`type` 不認得回 `400 VALIDATION_ERROR:unknown_type`。

```json
{
  "data": [
    { "alertId": "0f0b6a0e-…", "type": "KEY_GUESSING", "severity": "High", "status": "Open",
      "targetKind": "SourceIp", "target": "203.0.113.5", "tenantId": null,
      "count": 120, "threshold": 50, "windowMinutes": 5,
      "firstSeenAt": "…", "lastSeenAt": "…", "raisedAt": "…", "lastNotifiedAt": null,
      "acknowledgedBy": null, "acknowledgedAt": null, "resolvedBy": null, "resolvedAt": null, "resolution": null }
  ],
  "pagination": { "nextCursor": null, "hasMore": false, "totalCount": 1 }
}
```

`threshold`、`windowMinutes` 是成立當時的規則值。`tenantId` 只出現在 `Subject`、`Key` 類。

#### 3.9.5 POST /admin/security-alerts/{alertId}/acknowledge、/resolve

| 項目 | 值 |
|:-----|:---|
| Authorization | PlatformAdmin, SecurityAdmin |

`acknowledge` 無 body（僅 `Open` 可確認）；`resolve` 的 body 為 `{ "resolution": "…" }`。回應為更新後的告警物件。查無資料 `404 NOT_FOUND`；狀態不允許 `409 INVALID_STATE_TRANSITION`；缺結案說明或過長回 `400 VALIDATION_ERROR:resolution_required`／`resolution_too_long`。稽核動作 `SECURITY_ALERT_ACKNOWLEDGED`、`SECURITY_ALERT_RESOLVED`（租戶 `platform`）。

#### 3.9.6 GET／PUT /admin/security-alert-settings — 告警設定

| 項目 | 值 |
|:-----|:---|
| Authorization | GET：PlatformAdmin, SecurityAdmin；PUT：PlatformAdmin |

```json
{ "cooldownMinutes": 60,
  "rules": [ { "type": "KEY_GUESSING", "enabled": true, "threshold": 50, "windowMinutes": 5 }, "…其餘四條" ],
  "version": "0", "updatedAt": null, "updatedBy": null }
```

PUT 整份取代，body 為 `cooldownMinutes`（5–1440）、`rules`（五種各恰好一條；`threshold` 1–100000、`windowMinutes` 1–1440）與 `version`。缺欄、超出範圍、類型重複或缺少回 `400 VALIDATION_ERROR:settings_invalid`；`version` 不符回 `409 CONFLICT`。值沒有改變時不寫入、不稽核。變更產生稽核動作 `SECURITY_ALERT_SETTINGS_CHANGED`（租戶 `platform`，before／after 為冷卻時間與規則）。

---

## 4. Data Plane API（Internal）

> **用途**：Gateway / Sidecar / SDK 在每次 API 請求時呼叫，執行金鑰驗證與存取控制。
> **認證**：帶 `KeyValidator` 角色的 JWT（過渡期含 `System`，§2.1；ADR-024）。
> **效能要求**：此 API 的延遲直接影響所有業務 API 的回應時間。目標 p99 < 5ms（含快取命中；設計目標，非驗收門檻。驗收門檻為 P99 < 50ms 且 ≥ 100 RPS，見 ADR-017 Implementation Rule 6）。
>
> **對照**：[Design Doc §4.7 Validation Read Model](./design-doc.md#47-validation-read-model)

---

### 4.1 POST /api/internal/v1/validate-key — 金鑰驗證

#### Request

Gateway 不只傳金鑰字串，還必須提供驗證上下文，以便系統執行 IP 白名單、Scope 權限檢查。

```json
{
  "apiKey": "acme_prod_a1b2c3d4e5f6g7h8i9j0k1l2m3n4o5p6_xY9z",
  "sourceIp": "203.0.113.42",
  "requestedScope": "orders:read",
  "requestId": "gw-req-abc-123"
}
```

| 欄位 | 類型 | 必填 | 說明 |
|:-----|:-----|:-----|:-----|
| `apiKey` | String | 二擇一 | 完整金鑰字串（`Bearer` 金鑰） |
| `signature` | Object | 二擇一 | 簽章請求的事實（`Signature` 金鑰，見下） |
| `sourceIp` | String | 是 | 請求來源 IP（用於 IP 白名單檢查） |
| `requestedScope` | String | 是 | 目標 Endpoint 需要的 Scope（如 `orders:read`） |
| `requestId` | String | 否 | Gateway 請求追蹤 ID |

#### Response — 驗證成功 `200 OK`

不僅回答「是否合法」，還提供 Gateway 執行邊緣防禦所需的 Metadata。

```json
{
  "valid": true,
  "keyId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
  "tenantId": "550e8400-e29b-41d4-a716-446655440000",
  "consumerId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "environment": "Production",
  "scopes": ["orders:read", "orders:write"],
  "rateLimitConfig": {
    "quotaLimit": 10000,
    "quotaPeriod": "PT1H",
    "rateLimit": 100,
    "burstLimit": 150
  },
  "cacheable": true
}
```

| 欄位 | 說明 |
|:-----|:-----|
| `valid` | 金鑰是否通過所有驗證層 |
| `keyId` | Gateway 可用於日誌記錄、帳單計算 |
| `tenantId` / `consumerId` | Gateway 可注入至下游 Header（`X-Tenant-Id`、`X-Consumer-Id`） |
| `scopes` | Gateway 可執行細粒度 Endpoint 權限檢查 |
| `rateLimitConfig` | Gateway 執行限流決策 |

`sourceIp`、`requestedScope` 缺漏或空白、`apiKey` 與 `signature` 都沒給、或 `signature` 缺必要欄位時，回 `400`（§2.2 信封，`VALIDATION_ERROR:required_field_missing`），不走下面的 200 扁平回應。兩者都給回 `400` `VALIDATION_ERROR:credential_ambiguous`；`bodySha256` 不是 32 bytes 的 Base64 回 `400` `VALIDATION_ERROR:body_hash_invalid`。

#### 簽章請求（ADR-037）

```json
{
  "signature": {
    "method": "POST", "authority": "api.example.com", "path": "/orders", "query": "?a=1",
    "contentType": "application/json", "contentDigest": "sha-256=:…:", "bodySha256": "<Base64>",
    "signatureInput": "sig1=(…)…", "signature": "sig1=:…:"
  },
  "sourceIp": "203.0.113.42", "requestedScope": "orders:write"
}
```

| 欄位 | 必填 | 說明 |
|:--|:--|:--|
| `method` | 是 | 原樣（區分大小寫） |
| `authority` | 是 | 使用方對外看到的主機名稱（含非預設埠），不是改寫後的上游位址；只支援 https；系統比對前轉小寫並只去掉 `:443`，其他埠原樣保留 |
| `path` | 否 | 原始、未解碼；空值視為 `/` |
| `query` | 否 | 原始、未解碼、含開頭 `?`；`null`、`""`、`"?"` 都代表沒有 query（簽章基底中為 `?`）。其他值不以 `?` 開頭回 `400` `VALIDATION_ERROR:query_invalid` |
| `contentType`、`contentDigest` | 有內容時 | 請求的 `Content-Type`、`Content-Digest` 欄位值 |
| `bodySha256` | 是 | Gateway 對實際收到的內容（無內容即空字串）計算的 SHA-256，Base64。**不得抄 header**。等於空位元組的雜湊代表沒有內容 |
| `signatureInput`、`signature` | 是 | `Signature-Input`、`Signature` 欄位值，各最長 4 KiB；同名欄位多行時以 `, ` 串接 |

帶 `Content-Encoding` 的請求不在 profile 內：Gateway 回 415，不呼叫驗證。

**Gateway 對 `requestedScope` 的義務**（系統無從查核它是否對應實際被呼叫的資源，`Bearer` 與簽章請求皆適用）：決定它所用的路徑解讀必須與上游相同。路徑含可省略的百分比編碼（unreserved 字元被編碼）、`;` 參數、`.`／`..` 片段、編碼斜線（`%2F`、`%5C`）者應拒絕，不呼叫驗證，也不由 Gateway 改寫後放行；路由規則比對採最長前綴，不依設定順序。

簽章 profile：必簽 `@method`、`@authority`、`@path`、`@query`，有內容時加 `content-digest`、`content-type`（沒有內容時不強制，但列入簽章者仍須存在且正確）；不接受其他元件、重複元件或元件參數。參數必填 `created`、`nonce`（22–128 個 base64url 字元）、`keyid`（金鑰的 `keyId`）、`tag="apikeymgmt-v1"`；`expires`、`alg`（只能是 `ecdsa-p384-sha384`）可選；不接受其他參數。`@signature-params` 行由解析後的結構依 RFC 9421 §2.3 重新序列化，參數順序照送來的。簽章為 96 bytes 的 r‖s。`created` 可早於現在至多 300 秒、晚於現在至多 60 秒。帶本 tag 的簽章必須恰有一個。結構化欄位的重複鍵一律拒絕。

驗證順序：解析 → keyid 找公鑰 → 驗簽 → 時間窗 → 內容摘要 → 寫入 nonce → 狀態與到期 → IP → scope。通過驗簽的請求不論結果只能送一次。成功回應的 `cacheable` 為 `false`，Gateway 不得快取；`Bearer` 為 `true`。

#### Response — 驗證失敗

回傳明確錯誤碼，讓 Gateway 知道該回 `401` 還是 `403`。

```json
{
  "valid": false,
  "errorCode": "KEY_REVOKED",
  "httpStatusHint": 401,
  "detail": "The API key has been revoked."
}
```

**驗證失敗錯誤碼：**

| errorCode | httpStatusHint | 對應驗證漏斗層 | 說明 |
|:----------|:---------------|:---------------------|:-----|
| KEY_FORMAT_INVALID | 401 | Layer 1: 格式檢查 | 前綴/長度/checksum 不合法 |
| KEY_NOT_FOUND | 401 | Layer 4: 雜湊驗證 | Hash 不匹配（不區分「不存在」與「錯誤」以防列舉） |
| KEY_INACTIVE | 401 | Layer 2: 狀態檢查 | 金鑰狀態非 Active 或 Rotating |
| KEY_EXPIRED | 401 | Layer 2: 狀態檢查 | 金鑰已過期 |
| KEY_REVOKED | 401 | Layer 2: 狀態檢查 | 金鑰已撤銷 |
| IP_NOT_ALLOWED | 403 | Layer 3: IP 檢查 | 來源 IP 不在白名單 |
| SCOPE_INSUFFICIENT | 403 | Layer 5: 權限檢查 | 金鑰 Scope 不涵蓋請求的 Endpoint |
| SIGNATURE_INVALID | 401 | 簽章 | 驗簽通過前的任何失敗：格式、缺必簽元件、時間窗、未知 keyid、簽章不符（不細分） |
| CONTENT_DIGEST_MISMATCH | 401 | 簽章 | 簽章通過但內容雜湊與 `Content-Digest` 不符 |
| SIGNATURE_REPLAYED | 401 | 簽章 | 同一把金鑰的 nonce 已用過（包含先前被狀態、IP、scope 拒絕的請求）；重試必須重新簽章 |
| SIGNATURE_REQUIRED | 401 | Layer 5: 權限檢查 | `Bearer` 金鑰持有需要簽章的 scope；不計入金鑰的失敗指標 |
| TENANT_SUSPENDED | 403 | 租戶狀態 | 租戶為暫停且平台設定 `suspendedTenantBlocksKeys` 為 true（§3.7），或租戶查無資料；先於金鑰的狀態、IP、scope 判定，簽章請求仍在驗章與 nonce 之後；不計入金鑰的失敗指標。恢復租戶後立即可用 |

> **安全設計**：401 代表「你是誰」辨識失敗（金鑰無效）；403 代表「你不能」（金鑰有效但權限不足）。
> Gateway 根據 `httpStatusHint` 直接回傳對應的 HTTP Status 給客戶端。

---

## 5. BC Map ↔ API 對照表

統整所有 Bounded Context 的 Command / Query 與 API Endpoint 的對應關係。

### 5.1 Tenant Management

| Command / Query | HTTP | Endpoint | 外部暴露 |
|:----------------|:-----|:---------|:---------|
| C1: CreateTenant | POST | /admin/tenants | ✅ |
| C2: SuspendTenant | POST | /admin/tenants/{tenantId}/suspend | ✅ |
| C3: ReactivateTenant | POST | /admin/tenants/{tenantId}/reactivate | ✅ |
| C4: RegisterConsumer | POST | /tenants/{tenantId}/consumers | ✅ |
| C5: UpdateConsumer | PUT | /tenants/{tenantId}/consumers/{consumerId} | ✅ |
| Q: GetTenant | GET | /admin/tenants/{tenantId} | ✅ |
| Q: ListTenants | GET | /admin/tenants | ✅ |
| Q: ListConsumers | GET | /tenants/{tenantId}/consumers | ✅ |
| Q: GetConsumer | GET | /tenants/{tenantId}/consumers/{consumerId} | ✅ |
| Q: ValidateConsumer | — | — | ❌ 內部介面（I1，KL 同步查詢） |

### 5.2 Key Lifecycle

| Command / Query | HTTP | Endpoint | 外部暴露 |
|:----------------|:-----|:---------|:---------|
| C1: CreateApiKey | POST | /tenants/{tenantId}/consumers/{consumerId}/keys | ✅ |
| C2: RotateKey | POST | /tenants/{tenantId}/keys/{keyId}/rotate | ✅ |
| C3: LockKey | POST | /internal/keys/{keyId}/lock | ❌ 內部端點（I6，§3.2.10） |
| C4: UnlockKey | POST | /tenants/{tenantId}/keys/{keyId}/unlock | ✅ |
| C5: SuspendKey | POST | /tenants/{tenantId}/keys/{keyId}/suspend | ✅ |
| C6: ResumeKey | POST | /tenants/{tenantId}/keys/{keyId}/resume | ✅ |
| C7: RevokeKey | POST | /tenants/{tenantId}/keys/{keyId}/revoke | ✅ |
| C8: ExpireKey | — | — | ❌ System Agent Job |
| C9: CompleteGracePeriod | — | — | ❌ System Agent Job |
| Q: GetKey | GET | /tenants/{tenantId}/keys/{keyId} | ✅ |
| Q: ListKeysByConsumer | GET | /tenants/{tenantId}/consumers/{consumerId}/keys | ✅ |
| Q: SearchTenantKeys | GET | /tenants/{tenantId}/keys | ✅ |
| Q: ListScopes | GET | /scopes | ✅ |
| RevokeLeakedKeys | POST | /internal/security/leaked-keys | ❌ 內部端點（§3.2.9） |
| Q: GetPepperUsage | GET | /admin/pepper-usage | ✅（§3.2.13） |

### 5.3 Access Policy

| Command / Query | HTTP | Endpoint | 外部暴露 |
|:----------------|:-----|:---------|:---------|
| C1: CreatePolicy | — | — | ❌ 內部介面（I2，KL 交易內觸發） |
| C2: UpdateIpAllowlist | PUT | /tenants/{tenantId}/keys/{keyId}/policy/ip-allowlist | ✅ |
| C3: UpdateRateLimit | PUT | /tenants/{tenantId}/keys/{keyId}/policy/rate-limit | ✅ |
| Q: GetPolicy | GET | /tenants/{tenantId}/keys/{keyId}/policy | ✅ |

### 5.4 Monitoring & Detection

| Command / Query | HTTP | Endpoint | 外部暴露 |
|:----------------|:-----|:---------|:---------|
| C1: CreateRule | POST | /admin/detection-rules | ✅ |
| C2: UpdateRule | PUT | /admin/detection-rules/{ruleId} | ✅ |
| C3: ToggleRule | POST | /admin/detection-rules/{ruleId}/toggle | ✅ |
| C4: AcknowledgeAlert | POST | /tenants/{tenantId}/alerts/{alertId}/acknowledge | ✅ |
| C5: ResolveAlert | POST | /tenants/{tenantId}/alerts/{alertId}/resolve | ✅ |
| Q: ListRules | GET | /admin/detection-rules | ✅ |
| Q: ListAlerts | GET | /tenants/{tenantId}/alerts | ✅ |
| Q: ListSecurityAlerts | GET | /admin/security-alerts | ✅ |
| AcknowledgeSecurityAlert | POST | /admin/security-alerts/{alertId}/acknowledge | ✅ |
| ResolveSecurityAlert | POST | /admin/security-alerts/{alertId}/resolve | ✅ |
| Q: GetSecurityAlertSettings | GET | /admin/security-alert-settings | ✅ |
| UpdateSecurityAlertSettings | PUT | /admin/security-alert-settings | ✅ |

### 5.5 Audit & Compliance

| Command / Query | HTTP | Endpoint | 外部暴露 |
|:----------------|:-----|:---------|:---------|
| 事件消費（I3 + I5 + I9） | — | — | ❌ 內部事件訂閱 |
| Q: SearchAuditLogs | GET | /tenants/{tenantId}/audit-logs | ✅ |
| Q: ExportAuditLogs | POST | /tenants/{tenantId}/audit-logs/export | ✅ |
| Q: ExportAuditLogs（下載） | GET | /tenants/{tenantId}/audit-logs/exports/{exportId} | ✅ |
| Q: SearchSecurityEvents | GET | /admin/security-events | ✅ |
| CreateConsoleSession | POST | /console/sessions | ✅（僅管理介面伺服器端呼叫） |
| EndConsoleSession | DELETE | /console/sessions | ✅ |
| SignOutUser | POST | /admin/users/sign-out | ✅ |

### 5.7 Team Access

| Command / Query | HTTP | Endpoint | 外部暴露 |
|:----------------|:-----|:---------|:---------|
| C1: RegisterTeam | POST | /tenants/{tenantId}/teams | ✅ |
| C2: ChangeAdmins | PUT | /tenants/{tenantId}/teams/{teamId}/admins | ✅ |
| C3: RegisterScope | POST | /tenants/{tenantId}/teams/{teamId}/scopes | ✅ |
| C4: AssignScopeOwner | PUT | /admin/scopes/{scope}/owner | ✅ |
| C12: ApproveScope | POST | /admin/scopes/{scope}/approve | ✅ |
| C13: RejectScope | POST | /admin/scopes/{scope}/reject | ✅ |
| Q: ListScopeRegistrations | GET | /admin/scopes | ✅ |
| C5: RequestAccess | POST | /tenants/{tenantId}/teams/{teamId}/access-requests | ✅ |
| C6–C11 | POST | /tenants/{tenantId}/access-grants/{grantId}/{approve,reject,amend,approve-amendment,reject-amendment,revoke} | ✅ |
| Q: ListTeams / GetTeam / ListTeamScopes | GET | /tenants/{tenantId}/teams… | ✅ |
| Q: ListAccessGrants / GetAccessGrant | GET | /tenants/{tenantId}/access-grants… | ✅ |

### 5.6 Data Plane

| 操作 | HTTP | Endpoint | 用途 |
|:-----|:-----|:---------|:-----|
| ValidateKey | POST | /api/internal/v1/validate-key | Gateway / Sidecar 金鑰驗證 |

---

## 6. Endpoint 統計

| 分類 | Endpoint 數 |
|:-----|:-----------|
| Tenant Management | 9 |
| Key Lifecycle | 13 |
| Access Policy | 3 |
| Monitoring & Detection | 12 |
| Audit & Compliance | 7 |
| Team Access | 19 |
| Data Plane (Internal) | 1 |
| **總計** | **64** |
