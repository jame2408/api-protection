# 共用 HTTP 邊界專案 SharedWeb：錯誤信封單一來源與各 BC 自有映射

> Lead-in：`ApiProblem`（RFC 9457 錯誤信封）目前住在 KeyLifecycle，因為它是唯一有端點的 BC。Access Policy、Tenant Management、Monitoring、Audit 都要開端點後，信封必須能被多個 BC 使用，又不能讓 BC 互相參照。本 ADR 把信封抽到新專案 `SharedWeb`，並讓各 BC 自己註冊錯誤碼映射。

---

## Status

Accepted (2026-12-23)

同步項目（隨抽取 commit 一起落地）：`backend/ApiKeyManagement.slnx`、`backend/tests/Architecture.Tests/BoundedContextIsolationTests.cs` 的 `KnownNonBoundedContextAssemblies`、`docs/adr/adr-002-project-structure.md` §3 結構圖加列 `SharedWeb/` 並註明依據。

裁決依據：使用者 2026-12-22 以 /goal 指示「完成本專案開發，過程都自己決策」，委派協調者裁決。

---

## Context

### 現況

- `backend/src/KeyLifecycle/Http/ApiProblem.cs` 的類別註解明文：「Lives in the KeyLifecycle BC (the only BC exposing endpoints today); extract to a shared web helper if a second BC needs it.」
- 該類別的 `Map` 直接引用 `CreateApiKeyFailureCodes`、`RevokeKeyFailureCodes` 等 KeyLifecycle 常數，其他 BC 無法加列。
- `docs/adr/adr-002-project-structure.md` Implementation Rule 3：「BC 之間不直接 csproj 參照」。因此 Access Policy 不能引用 `ApiKeyManagement.KeyLifecycle.Http`。
- `backend/src/SharedKernel/Domain/Actor.cs` 註解：「SharedKernel must not pick up an ASP.NET Core package dependency」。因此也不能搬進 SharedKernel。

第二個 BC 的端點即將落地，觸發條件成立。

### 易混淆概念釐清

| 概念 | 是什麼 | 本 ADR 是否規範 |
|---|---|---|
| RFC 9457 錯誤信封 | control plane 所有失敗回應的形狀 | ✅ |
| validate-key 的扁平失敗 body | Data Plane 內部 RPC 的刻意例外 | ❌（維持現狀） |
| 業務規則、領域型別 | 各 BC 的 Domain／SharedKernel | ❌ |

---

## Decision

### 1. 新增 `backend/src/SharedWeb/`（`ApiKeyManagement.SharedWeb`）

只承載「回傳 `IResult`、讀 `HttpContext`」的 HTTP 邊界工具。依賴方向：`BC → SharedWeb → SharedKernel`。SharedWeb 不得依賴任何 BC 或 Infrastructure。

### 2. 各 BC 自己註冊錯誤碼映射

```csharp
// before：單一靜態字典硬編所有碼，只有 KeyLifecycle 能改
private static readonly Dictionary<string, (int, string)> Map = new() { [RevokeKeyFailureCodes.KeyNotFound] = (404, "Key Not Found"), … };

// after：各 BC 的 Module 註冊自己的映射，信封解析時彙整
services.AddSingleton(new FailureStatusMap(new Dictionary<string, FailureStatus> { … }));
```

- 共用碼（`FORBIDDEN`、`NOT_FOUND`、`CONFLICT`、`INVALID_STATE_TRANSITION`、`VALIDATION_ERROR` 前綴、`KEY_IN_TERMINAL_STATE` 等跨 BC 重複者）由 SharedWeb 內建一次；BC 只註冊自己獨有的碼。
- 同一個碼被重複註冊且狀態不同時，啟動即失敗。

### 3. SharedWeb 可放的其他邊界工具

分頁參數解析與分頁回應外形（`docs/design/api-spec.md` §2.3）、租戶路徑授權 filter。不得放業務判斷。

---

## Rationale

### 為什麼選獨立專案

它同時滿足「BC 不互相參照」與「SharedKernel 不碰 ASP.NET」兩條既有規則，而且編譯器就能擋住反向依賴。

### 為什麼不擴張成通用框架

目前需求只有信封、分頁與授權 filter。放更多東西進去會讓它變成新的雜物間。

### 為什麼映射用註冊而不是集中檔

集中檔必須引用所有 BC 的常數，等於重建 BC 間的耦合。

---

## Consequences

### Positive

- 錯誤信封維持單一來源，新 BC 加端點不必複製。
- 錯誤碼與其 HTTP 狀態留在擁有它的 BC。

### Negative / Trade-offs

- 多一個專案。
  - Mitigation: 內容限定 §1 與 §3；架構測試把它列為非 BC，但 BC 隔離規則仍全數適用。
- 映射改為 DI 註冊後，漏註冊要到執行期才發現（落到 500）。
  - Mitigation: 每個失敗碼都有 BDD 場景斷言狀態碼；未映射碼仍回完整信封並保留 `errorCode`。

---

## Alternatives Considered

### Alternative A: 每個 BC 複製一份 ApiProblem

Rejected. 五份信封必然漂移，違反單一來源。

### Alternative B: 搬進 SharedKernel

Rejected. SharedKernel 會因此依賴 ASP.NET Core，違反 ADR-024 §3 的既有界線。

### Alternative C: 放在 Host

Rejected. Host 參照各 BC，BC 再參照 Host 會循環引用，無法編譯。

---

## Implementation Rules

1. RFC 9457 信封只存在於 `backend/src/SharedWeb/`；BC 內不得另建。
2. SharedWeb 只能參照 SharedKernel 與 ASP.NET Core 共用框架。
3. 各 BC 的 `{BC}Module.cs` 註冊自己獨有的 `FailureStatusMap`；跨 BC 共用碼只在 SharedWeb 宣告一次。
4. **驗收**：

   ```bash
   git --no-pager grep -n -E 'ApiKeyManagement\.(KeyLifecycle|AccessPolicy|Audit|Monitoring|TenantManagement|Infrastructure)' -- backend/src/SharedWeb/
   # 預期 0 命中
   ```

5. 任何提案修改 1–4，必須先開新 ADR。
