# 系統帳號角色拆分：驗證、洩漏通報、鎖定各用各的

> Lead-in：所有系統呼叫者共用一個 `System` 角色，Gateway 的權杖外洩就等於交出撤銷與鎖定金鑰的能力。本 ADR 依用途拆成三個角色，並固化舊角色的過渡與關閉方式。

---

## Status

Accepted (2026-12-24)

- 修訂 ADR-024 §2 的 `System` 角色與 ADR-036 §2「角色值必須是既有五種之一」：認得的角色增為八種，其中 `System` 只供過渡。
- 同步項目（同 commit）：`docs/operations.md`、`docs/adr/README.md`、ADR-024 與 ADR-036 的 Status、`README.md`。`docs/design/api-spec.md` 隨實作的 commit 修改，切換步驟在 `docs/sop/sop-03-machine-roles.md`。

---

## Context

### 現況

三個內部端點都只要求同一個角色：

```csharp
// ValidateKeyEndpoint、RevokeLeakedKeysEndpoint、LockKeyEndpoint
.RequireAuthorization(policy => policy.RequireRole("System"));
```

- Gateway 只需要驗證金鑰，它的權杖卻能鎖定任何租戶的金鑰，也能通報外洩讓金鑰被撤銷。
- Gateway 是對外的元件，權杖放在最容易被攻擊的位置。
- ADR-036 規定一個權杖只能有一個本系統認得的角色，所以不能靠「多給一個角色」漸進切換。

### 易混淆概念釐清

| 概念 | 是什麼 | 本 ADR 是否規範 |
|---|---|---|
| 系統帳號的角色 | Gateway、掃描工具等程式使用 | ✅ |
| 人員角色 | PlatformAdmin 等四種 | ❌（不變） |
| 內建偵測引擎的自動鎖定 | 在 API 行程內執行，不經 HTTP | ❌（不受影響） |
| API 使用方的金鑰 | 由 scope 決定能做什麼 | ❌ |

---

## Decision

### 1. 三個角色，各只能呼叫一個端點

| 角色 | 端點 | 給誰 |
|---|---|---|
| `KeyValidator` | `POST /api/internal/v1/validate-key` | Gateway |
| `LeakReporter` | `POST /internal/security/leaked-keys` | 洩漏掃描工具 |
| `KeyLocker` | `POST /internal/keys/{keyId}/lock` | 外部偵測系統 |

```text
before：Gateway 的權杖 → 鎖定別人的金鑰 → 200
after ：Gateway 的權杖 → 鎖定別人的金鑰 → 403，並記 ROLE_DENIED
```

三者在稽核中都是系統操作者（`ActorType.System`）。一個程式需要兩種用途時，使用兩個 client。

### 2. `System` 過渡期可用，以設定關閉

`Jwt:AcceptLegacySystemRole` 預設 `true`；設為 `false` 後，帶 `System` 的權杖一律 401。非 Development 環境開著時，啟動記一筆 Warning。

### 3. 看得出誰還在用舊角色

每次接受舊角色就累加指標 `apikeymgmt.auth.legacy_system_role`；每個使用者識別碼（`sub`）第一次出現時記一筆 Warning。關閉前以這兩項確認沒有人在用。

### 本 ADR 不處理

mTLS、依租戶限制系統帳號、撤銷已簽發的權杖、移除 `System` 的時間表（由各部署依 SOP-03 完成切換後關閉）。

---

## Rationale

### 為什麼是三個角色而不是更細的權限

目前只有三個內部端點，一對一最容易理解與盤點。權限清單需要另一套設定與檢查，現在沒有需求。

### 為什麼過渡期預設接受舊角色

預設拒絕會讓升版當下所有 Gateway 的驗證失敗，等於全面停機。換來的風險與升版前相同，並有 Warning 與指標提醒去關閉。

### 為什麼不讓一個權杖同時帶新舊角色

ADR-036 的「恰好一個角色」擋掉了 IdP 設定錯誤造成的權限疊加。為了過渡放寬它，會留下比要解決的問題更難察覺的漏洞；另建 client 就能不停機切換。

---

## Consequences

### Positive

- Gateway 權杖外洩時，對方只能查詢自己已經持有的金鑰是否有效。
- 從權杖的角色就看得出用途，盤點與輪換容易。

### Negative / Trade-offs

- IdP 要多管理兩個 client。
  - Mitigation: 沒有外部掃描或偵測系統的部署，只需要 `KeyValidator` 一個。
- 過渡期內舊權杖仍有全部權限。
  - Mitigation: SOP-03 列出關閉的條件；啟動 Warning 會持續提醒。
- 在舊 client 上直接加新角色會讓驗證全面失敗（401）。
  - Mitigation: SOP-03 與手冊都寫明要另建 client。

---

## Alternatives Considered

### Alternative A: 維持單一角色，改用 NetworkPolicy 區分

Rejected. 能在叢集建立 Pod 的人都能加上 label；而且同一個 Gateway 連得到 API，就連得到全部內部端點。

### Alternative B: 直接移除 `System`

Rejected. 升版與換權杖必須同時完成，否則金鑰驗證全面中斷。

### Alternative C: 以 OAuth scope 表達權限

Rejected. 本系統的授權一律依角色判定，為三個端點引進第二套機制，會讓「誰能做什麼」要查兩個地方。

---

## Implementation Rules

1. 內部端點各自只接受自己的角色與過渡期的 `System`；新增內部端點時要新增角色，不得沿用現有的。
2. 三個新角色不得列入任何租戶或管理端點。
3. 接 IdP 時，一個權杖只能帶一個本系統認得的角色（ADR-036）。對稱金鑰模式沒有這項檢查，由簽發者負責。
4. 舊角色的接受與否只在權杖驗證完成處判定，兩種驗證模式一致。
5. 指標不帶使用者識別碼；識別碼只寫日誌，且次數有上限。
6. **驗收**：

   ```bash
   git --no-pager grep -n 'RequireRole("System")' -- backend/src
   # 預期 0 命中
   ```

7. 任何提案修改 1–6，必須先開新 ADR。
