# OpenAPI 由程式產生，並由測試驗證

> Lead-in：使用方與其 AI 需要一份可直接串接的 API 文件。目前產生的 OpenAPI 只在開發環境開放，而且 26 個端點的請求結構撞名、沒有回應與錯誤碼。本 ADR 讓它由程式產生、放進 repo、由測試證明與實際行為一致。

---

## Status

Accepted (2027-01-01)

- 裁決依據：使用者 2026-12-31 提出公開 OpenAPI 的需求，2027-01-01 核准分成兩份並由 CI 比對。
- 同步項目：`docs/api/`（新）、`docs/design/api-spec.md`、`docs/README.md`、`README.md`、`docs/sop/sop-04-gateway-integration.md`、`docs/sop/sop-13-api-consumer-onboarding.md`、`docs/verification-matrix.md`、`docs/adr/README.md`、`docs/adr/adr-054-documents-skip-build-and-tests.md`（註明清單已改）、`.github/workflows/ci.yml` 與 `code-scanning.yml`（略過清單）。

---

## Context

2026-12-31 實際產生一份檢查：

| 項目 | 結果 |
|---|---|
| 端點 | 68 |
| 有回應結構、錯誤碼、說明、認證方式 | 0 |
| 共用同一個 `Request` 結構的端點 | 26 |

```csharp
// 每個端點各自宣告 Request，OpenAPI 只看型別名稱，後者全部指向第一個
public static class CreateApiKeyEndpoint { public record Request(...); }
public static class ValidateKeyEndpoint  { public record Request(...); }
```

照這份文件串接，25 個端點的欄位都是錯的。另一方面，手寫的 `docs/design/api-spec.md` 有兩千多行欄位表，每次改 API 都要人工同步。

---

## Decision

### 1. 分成兩份，依角色自動歸類

| 檔案 | 收錄 | 給誰 |
|---|---|---|
| `docs/api/integration.openapi.json` | `TenantAdmin`、`Consumer` 或系統帳號角色能呼叫的端點 | 使用 API 的團隊、Gateway、掃描與偵測工具 |
| `docs/api/admin.openapi.json` | 其餘端點 | 平台與資安管理員 |

歸類由端點的角色設定決定，不另外登記。只供管理介面使用的登入紀錄端點（`/api/v1/console/`）歸在第二份。

### 2. 檔案放進 repo，正式環境不開網址

使用方直接讀檔案，不需要連到系統。`/openapi/` 端點維持只在開發環境開放。

### 3. 端點宣告自己會回什麼

```csharp
// before
app.MapPost(Route, handler).RequireAuthorization(...);
// after
app.MapPost(Route, handler)
    .RequireAuthorization(...)
    .WithName("CreateApiKey").WithSummary("建立金鑰").WithTags("金鑰")
    .Produces<CreateApiKeyResponse>(StatusCodes.Status201Created)
    .ProducesFailures(CreateApiKeyFailureCodes.NameDuplicate, ...);
```

- `ProducesFailures` 只列錯誤碼，HTTP 狀態由既有的對照表查出，不重複填寫。
- 所有端點共通的錯誤（401、403、429、413、503 等）由文件轉換程式統一加入。
- 結構名稱加上所屬端點，例如 `CreateApiKeyRequest`，撞名時產生失敗。
- 認證方式與可用角色由授權設定產生。

### 4. 兩道檢查

1. **檔案與程式一致**：測試重新產生兩份文件並與 repo 的檔案比對，不同就失敗。
2. **文件與行為一致**：功能測試期間，每個實際回應的狀態碼、錯誤碼與本文欄位都必須符合文件，否則測試失敗。本文多出文件沒有的欄位、缺少必有的欄位、型別或列舉值不符，都算不符合。通過處理的請求本文也要符合文件。

### 5. `api-spec.md` 只留 OpenAPI 表達不了的規則

欄位表、範例與錯誤碼表移除，保留授權判定、錯誤格式、限速、簽章規則、可見範圍等說明。

### 6. 串接指南說明呼叫順序

`docs/api/README.md` 以五張循序圖說明取得金鑰、簽章呼叫、Gateway 驗證、輪替與撤銷，是人與 AI 的入口。欄位不在指南重寫；它提到的操作與 JSON 範例由測試比對 OpenAPI。圖中的先後順序沒有自動檢查，改流程時要人工更新。

### 7. `docs/api/` 的改動要跑測試

ADR-054 讓只改文件的推送略過測試，清單原本是整個 `docs/**`。測試現在會讀 `docs/api/`，依 ADR-054 規則 3 不得列入，所以改為逐一列出 `docs/adr/`、`docs/design/`、`docs/sop/`、`docs/standards/`。代價是只改 `docs/` 第一層的檔案時也會跑完整檢查。

不在範圍：產生各語言的 SDK；線上瀏覽介面；API 版本策略。

---

## Rationale

### 為什麼依角色歸類

角色設定本來就決定誰能呼叫，不會與文件不一致。人工維護的清單在新增端點時容易漏掉。

### 為什麼要第二道檢查

第一道只證明檔案是新的，不能證明宣告是對的。宣告漏了一個錯誤碼，兩邊仍然一致。功能測試已涵蓋大部分的回應，用它驗證不需要另寫測試。

### 為什麼不在正式環境開放

內容與檔案相同，開放只會多一個要防護的入口。

---

## Consequences

### Positive

- 使用方與 AI 可以直接用一個檔案串接。
- 改 API 時不必再手動同步欄位表。

### Negative / Trade-offs

- 每個端點要多寫幾行宣告。
  - Mitigation: 共通部分集中處理；漏寫會被第二道檢查擋下。
- 沒有被功能測試觸發的回應，宣告錯了不會被發現。
  - Mitigation: 錯誤碼必須存在於對照表，狀態由它查出；審查時留意宣告了但沒有測試的錯誤碼。

---

## Alternatives Considered

### Alternative A: 手寫 OpenAPI

Rejected. 與手寫欄位表有相同的問題，改了程式就會過期。

### Alternative B: 只有一份，管理端點也放進去

Rejected. 使用方用不到，也會讓 AI 嘗試呼叫沒有權限的端點。

### Alternative C: 只在執行中的系統提供

Rejected. 使用方要先有連線與帳號才看得到，也無法在 PR 看出 API 變了什麼。

---

## Implementation Rules

1. 每個端點必須宣告名稱、摘要、成功回應與可能的錯誤碼；結構名稱不得重複。
2. HTTP 狀態由錯誤碼對照表產生，不在端點另外填寫。
3. 兩份檔案必須與程式產生的結果相同，由測試檢查。
4. 功能測試中，回應的狀態碼、錯誤碼或本文與文件不符時，測試必須失敗。
5. 正式環境不得開放 `/openapi/`。
6. 串接指南提到的操作必須存在於 OpenAPI，JSON 範例必須符合請求結構，由測試檢查。
7. **驗收**：

   ```bash
   dotnet test backend/tests/FunctionalTests/ --filter "FullyQualifiedName~OpenApi"
   # 預期：全部通過
   ```

8. 任何提案修改 1–7，必須先開新 ADR。
