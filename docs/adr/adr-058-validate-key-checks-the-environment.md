# 驗證端點強制檢查金鑰的環境

> Lead-in：需求 R-GOV-04 要求 Sandbox 與 Production 金鑰不可混用，但目前沒有任何一方檢查。Gateway 不在本專案範圍，寫在文件裡的要求無法強制。本 ADR 讓 `validate-key` 必填環境，由本系統判斷。

---

## Status

Accepted (2027-01-01)

- 裁決依據：使用者 2027-01-01 核准由驗證端點強制檢查 `environment`。
- 同步項目：`docs/design/api-spec.md` §4.1、`docs/design/prd.md` R-GOV-04、`docs/sop/`（SOP-01、03、04、06）、`README.md`、`samples/request-signing/`、`docs/adr/README.md`、`deploy/` 與 `perf/` 內呼叫驗證端點的腳本。

---

## Context

```csharp
// ValidateKeyHandler：只回傳環境，不判斷
Environment: apiKey.Environment,
```

同一套系統同時發出兩種環境的金鑰，scope 名稱也相同。Sandbox 金鑰只要持有 `orders:read`，正式環境的 Gateway 就會放行。測試金鑰通常保管較鬆，外洩後可直接用來呼叫正式 API。

Gateway 由使用方提供，本專案只有參考實作。要求 Gateway 自行比對時，漏做不會有任何徵兆。

---

## Decision

### 1. `validate-key` 必填 `environment`

```json
// before
{ "apiKey": "…", "sourceIp": "…", "requestedScope": "orders:read" }
// after
{ "apiKey": "…", "sourceIp": "…", "requestedScope": "orders:read", "environment": "Production" }
```

- 值是 `Sandbox` 或 `Production`，區分大小寫，表示「這個 Gateway 服務的環境」。
- 沒給或空白回 400 `VALIDATION_ERROR:required_field_missing`，其他值回 400 `VALIDATION_ERROR:environment_invalid`。
- Bearer 與簽章請求都適用。

### 2. 不符時拒絕

回 `valid: false`、`errorCode: ENVIRONMENT_MISMATCH`、`httpStatusHint: 403`。檢查排在金鑰狀態與到期之後、IP 白名單之前。

### 3. 不計入金鑰的失敗統計

環境不符不觸發失敗次數與失敗率規則，但照常記錄安全事件。Gateway 的環境設錯時，所有正常金鑰都會不符；計入會自動鎖定整批金鑰。與 `SIGNATURE_REQUIRED`、`TENANT_SUSPENDED` 的處理相同。

### 4. 參考 Gateway 以必填設定提供環境

`Gateway:Environment` 沒設或值不合法時拒絕啟動，不提供預設值。環境不取自使用方的請求。

不在範圍：把環境綁在 Gateway 的登入權杖上；金鑰可用環境的種類。

---

## Rationale

### 為什麼由驗證端點檢查

這是本專案唯一能強制的地方。必填欄位讓漏做的 Gateway 在第一次呼叫就失敗，而不是上線後默默放行。做法與 `requestedScope` 一致：Gateway 說明情境，由本系統判斷。

### 為什麼不給預設值

預設 `Production` 會讓測試環境的 Gateway 看起來正常，預設 `Sandbox` 則相反。兩者都會掩蓋漏設定。

---

## Consequences

### Positive

- 測試金鑰不能用在正式環境，反之亦然，不依賴各 Gateway 的實作。

### Negative / Trade-offs

- 驗證契約不相容，舊的呼叫端會收到 400。
  - Mitigation: 系統尚未上線；參考 Gateway、腳本與文件在同一個 PR 更新。
- Gateway 仍可能填錯自己的環境。
  - Mitigation: SOP-04 的驗收加一項：用另一個環境的金鑰呼叫必須回 403。

---

## Alternatives Considered

### Alternative A: 只在 SOP-04 要求 Gateway 比對

Rejected. 漏做沒有徵兆，也沒有測試能發現。

### Alternative B: `environment` 選填，有給才檢查

Rejected. 漏填等於沒有檢查，回到現況。

### Alternative C: 把環境放進 Gateway 的登入權杖

Rejected. 強制力更高，但每個環境都要在 IdP 建立不同的帳號與宣告。日後需要時可在本決策之上加做。

### Alternative D: 兩種環境各部署一套系統

Rejected. 維運成本加倍，現有的單一系統管理兩種環境是既定設計。

---

## Implementation Rules

1. `environment` 必填且只收 `Sandbox`、`Production`；不得提供預設值或關閉檢查的設定。
2. `ENVIRONMENT_MISMATCH` 不得計入金鑰的失敗統計，並有測試證明 Gateway 設錯環境不會鎖定金鑰。
3. Bearer 與簽章請求各有一條環境不符的場景。
4. **驗收**：

   ```bash
   git --no-pager grep -nE 'requestedScope' -- deploy docs/sop perf samples | grep -v environment
   # 逐筆確認：每個送出的請求本文都帶 environment
   ```

5. 任何提案修改 1–4，必須先開新 ADR。
