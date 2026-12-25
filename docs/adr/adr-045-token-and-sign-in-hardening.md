# 權杖與登入收緊：依 RFC 與 ASVS 補上的檢查

> Lead-in：逐條對照 JWT、OAuth、OIDC 的現行規範後，有幾項檢查缺漏，或只靠手冊提醒。本 ADR 記下補了哪些、哪些刻意不照做，以及對稱金鑰模式的定位。

---

## Status

Accepted (2026-12-25)

- 修改：ADR-024 §1，對稱金鑰模式改為只收 HS256，並可選擇檢查 `aud`。
- 補充：ADR-036 的登入流程與 API 驗章。
- 同步項目（同 commit）：`docs/adr/README.md`。`docs/design/api-spec.md`、手冊與 SOP-02 隨實作的 commit 修改。逐條對照見 `docs/standards/README.md`。

---

## Context

### 現況

- API 只設 `Authority`，不比對 IdP metadata 的 `issuer`；RFC 8414 §3.3 規定不一致時不得使用。
- 不看權杖的 `typ`：別種用途的 JWT（例如 logout token）若 audience 相同，會被當成存取權杖。
- 對稱金鑰模式不檢查 `aud`，正式環境使用時也沒有警告。
- 管理介面不驗 ID token 的簽章；沒有要求重新驗證的時限，IdP 的單一登入可以無限續登。

### 易混淆概念釐清

| 概念 | 是什麼 | 本 ADR 是否規範 |
|---|---|---|
| 存取權杖 | API 驗證的憑證 | ✅ |
| ID token | 管理介面用來確認登入結果，API 不收 | ✅ |
| 多因素驗證 | 由 IdP 執行 | ❌（SOP-02） |

---

## Decision

### 1. API

- metadata 的 `issuer` 必須等於 `Jwt:Authority`（只容許結尾斜線差異），否則不採用其金鑰，服務不就緒。
- `typ` 只收未標示、`JWT`、`at+jwt`；`Jwt:RequireAccessTokenType=true` 時只收 `at+jwt`。
- 對稱金鑰模式只收 HS256；設了 `Jwt:Audience` 就檢查。非開發環境使用時啟動警告，不禁止（使用者裁決）。

```text
before：typ=logout+jwt、audience 相同 → 接受
after ：typ=logout+jwt → 401
```

### 2. 管理介面

- 以 IdP 的公鑰驗 ID token 簽章。
- 要求 12 小時內在 IdP 真正驗證過（`max_age`，可設 15 分鐘到 24 小時），並自行核對 `auth_time`。
- 別的網站不能替使用者發起登入。
- 對外網址是 http 而 cookie 為 secure 時拒絕啟動；其他明文設定啟動時警告。

### 3. 回應

401 與 403 依 RFC 6750 附 `WWW-Authenticate`，不附失敗細節。所有 API 回應為 `Cache-Control: no-store`。

### 本 ADR 不處理

DPoP、mTLS 綁定、`private_key_jwt`、敏感操作前再驗證、由權杖確認是否用了多因素驗證。

---

## Rationale

### 為什麼不強制 `at+jwt`

許多 IdP 不發這個值，強制會擋掉正當的部署。提供選項，讓做得到的環境開啟。

### 為什麼不另加閒置計時器

權杖效期 15 到 30 分鐘已比同數字的閒置登出更嚴，再加計時器只多出複雜度。

### 為什麼不禁止對稱金鑰模式

沒有 IdP 的環境需要它。風險是持有金鑰的人能簽出任何身分，所以每次啟動都提醒。

---

## Consequences

### Positive

- 設定指錯 IdP 時在啟動就看得到，不會默默信任另一個簽發者。
- 三種不同用途的 JWT 不再只靠手冊叮嚀來區隔。

### Negative / Trade-offs

- 以容器內網址當 `Authority`、IdP 卻以對外網址當 issuer 的部署，升級後無法就緒。
  - Mitigation: 日誌寫明原因；手冊列入升級注意事項。
- IdP 必須在 ID token 附 `auth_time`。
  - Mitigation: 送出 `max_age` 時 OIDC 規範本來就要求附上；缺少時登入頁明說。

---

## Alternatives Considered

### Alternative A: 只在手冊提醒

Rejected. 設定錯誤正是手冊沒被照做的時候。

### Alternative B: 強制 `typ` 為 `at+jwt`

Rejected. 見 Rationale。

### Alternative C: 改用向 IdP 查詢權杖狀態

Rejected. 不是每個 IdP 都支援；IdP 停機時所有管理操作都會中斷。

---

## Implementation Rules

1. 不得採用 `issuer` 與設定不符的 metadata 的金鑰。
2. 不得接受 `typ` 標示為其他用途的權杖。
3. 對稱金鑰模式只收 HS256，非開發環境使用時須警告。
4. 管理介面須驗 ID token 簽章，並核對 `auth_time`；不得只送 `max_age` 就當作已執行。
5. 401、403 的標頭與內容不得透露驗證失敗的細節。
6. 任何提案修改 1–5，必須先開新 ADR。
