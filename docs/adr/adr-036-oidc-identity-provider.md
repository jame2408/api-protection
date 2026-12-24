# 外部身分提供者：API 以 OIDC 金鑰驗章，管理介面走授權碼流程

> Lead-in：ADR-024 以單一對稱金鑰驗證 JWT，並把「非對稱簽章／外部 IdP」留給未來 ADR；ADR-034 的管理介面因此只能貼 token 登入。本 ADR 補上標準 OIDC，不綁定特定廠商。

---

## Status

Accepted (2026-12-23)

- §2 的角色清單由 `docs/adr/adr-041-machine-roles.md` 擴充；「恰好一個角色」的規則不變。

- 修訂 `docs/adr/adr-024-control-plane-jwt-auth-and-actor-propagation.md` §1：對稱金鑰由唯一模式改為兩種模式之一；§2 claims 語意不變。
- 補充 `docs/adr/adr-034-admin-console-and-deployment.md` §1 的登入方式；token 不進瀏覽器腳本的規則不變。

同步項目：`docs/design/api-spec.md` §2.1、`docs/operations.md`、`README.md`、`deploy/k8s/`。

裁決依據：使用者 2026-12-22 以 /goal 指示「完成本專案開發，過程都自己決策」，委派協調者裁決。

---

## Context

### 現況

- `docs/adr/adr-024-control-plane-jwt-auth-and-actor-propagation.md` §1：「issuer / audience 本階段**不驗**（單一簽發者、對稱金鑰情境無鑑別價值，多簽發者時另開 ADR）」。
- 對稱金鑰的持有者能偽造任何角色；正式環境的身分應由公司 IdP 管理。
- `docs/adr/adr-034-admin-console-and-deployment.md` §1：「接上 OIDC 時只需替換登入頁與 session 建立處」。

---

## Decision

### 1. API 二擇一

| 模式 | 設定 | 驗證 |
|---|---|---|
| OIDC | `Jwt:Authority`、`Jwt:Audience` | 由 discovery 取得公鑰；issuer、audience、效期、簽章全驗；只收非對稱演算法 |
| 對稱金鑰 | `Jwt:SigningKey` | 維持 ADR-024 現狀，供開發與測試 |

兩者同時設定或都沒設定，啟動即失敗。`Jwt:Authority` 在非 Development 環境必須是 https。

### 2. claims 名稱可對應，語意不變

`Jwt:Claims:{Role,TenantId,ConsumerId}` 可指定 IdP 使用的 claim 名稱，預設同 api-spec §2.1。角色值必須是既有五種之一；多值時沒有唯一匹配就拒絕。Gateway 等系統呼叫者以 client credentials 取得帶 `System` 角色的 token。

### 3. 管理介面走授權碼＋PKCE

- BFF 是 confidential client；`state`、`nonce`、`code_verifier` 存在短效加密 cookie。
- 取得的 access token 存入既有加密 session，效期取 token 的 `exp`；不保存 refresh token，到期重新登入。
- 設定了 OIDC 時停用貼 token 登入。
- 登出同時導向 IdP 的 end-session 端點。
- 登入後的返回路徑只接受站內相對路徑。

---

## Rationale

### 為什麼不同時接受兩種 token

對稱金鑰一旦與 OIDC 並存，它就成了繞過 IdP 的後門，也帶來演算法混淆的風險面。

### 為什麼不存 refresh token

管理介面權限高，縮短可用時間比省一次登入重要；IdP 的 SSO session 會讓重新登入幾乎無感。

### 為什麼 claims 可設定

各家 IdP 對自訂 claim 的命名限制不同，寫死名稱會迫使每次整合都改程式。

---

## Consequences

### Positive

- 正式環境的人員異動、MFA、停權都由 IdP 管理。
- API 不再持有能偽造 token 的祕密。

### Negative / Trade-offs

- API 啟動後首次驗證依賴 IdP 的 discovery 端點。
  - Mitigation: 中介軟體會快取公鑰並自動更新；IdP 短暫不可用時已快取的公鑰仍可驗證。
- IdP 的 access token 可能超過單一 cookie 上限。
  - Mitigation: session cookie 分段儲存。

---

## Alternatives Considered

### Alternative A: 內建身分服務（例如自架帳號系統）

Rejected. 超出系統職責，見 ADR-034 Alternative B。

### Alternative B: 由反向代理驗證並以 header 傳遞身分

Rejected. API 會信任任何能直連它的呼叫者；縱深防禦歸零。

### Alternative C: 只支援單一廠商 SDK

Rejected. 標準 OIDC 已足夠，不需要綁定。

---

## Implementation Rules

1. 兩種驗證模式互斥，啟動時檢查。
2. OIDC 模式必驗 issuer 與 audience，並限定非對稱演算法。
3. access token、code、state 不得出現在瀏覽器腳本可讀處或日誌。
4. 以真實 IdP 容器做端到端驗證後才算完成。
5. 任何提案修改 1–4，必須先開新 ADR。
