# AI 代理人代表人操作管理 API，權限另外限縮

> Lead-in：使用者要讓 AI 代理人直接操作管理 API。現在 AI 只能借用人的權杖，權限與本人相同，稽核也分不出是誰操作。本 ADR 定義如何辨識 AI、它能做什麼，以及稽核怎麼記。

---

## Status

Accepted (2027-01-01)

- 裁決依據：使用者 2027-01-01 核准第 1 階段的設計、兩項額外限制與 13 個場景。
- 補充：ADR-024 §3 的 Actor 增加代為操作的 AI；ADR-042 的限速增加 AI 的額度。其餘規則不變。
- 同步項目：`docs/design/api-spec.md` §2.1、§2.8、`docs/operations.md`、`docs/sop/sop-02-identity-provider.md`、`docs/standards/personal-data.md`、`docs/api/`、`docs/verification-matrix.md`、`docs/adr/README.md`、`tasks/todo.md`。

---

## Context

AI 可能讀到惡意內容（例如資料欄位裡的文字），而做出使用者沒有要求的操作。寫在提示裡的限制擋不住，必須由 API 強制執行。

目前的權杖只有人員角色與系統帳號角色。AI 拿到 `TenantAdmin` 的權杖，就能撤銷全部正式環境的金鑰。

---

## Decision

### 1. 以取得權杖的 client 辨識 AI

AI 工具使用自己的 OAuth client，由人登入授權。系統讀權杖的 `client_id`，沒有時讀 `azp`；兩者都有但不同時回 401。

| 設定 | 內容 |
|---|---|
| `Jwt:HumanClients` | 人用的 client，例如管理介面。**功能的開關**：有設定就依 client 分辨 |
| `Jwt:AgentClients` | AI 的 client。可以沒有，代表目前沒有任何 AI 可用 |

兩份都沒有設定就是關閉，行為與之前相同。設定了 `Jwt:HumanClients` 後，人員角色的權杖若 client 不在任一份清單，回 401；所以把 AI 從清單移除後（包括最後一個），它的權杖被拒絕，不會變成本人。系統帳號角色的權杖不受 `Jwt:HumanClients` 限制。

以下情況服務拒絕啟動：只設定 `Jwt:AgentClients`、同一個 client 列在兩邊、任一個清單鍵的值是單一字串（含空字串與 JSON 的空陣列）。

### 2. AI 的權限是本人權限的一部分

- AI 只能代表 `TenantAdmin` 與 `Consumer`。租戶與 Consumer 的限制照舊。
- 端點預設不開放給 AI，逐一標明才開放。沒有標明者回 403 `AGENT_NOT_ALLOWED`。
- 是否開放寫進 OpenAPI 的端點說明。

| 開放 | 操作 |
|---|---|
| 查詢 | scope、金鑰政策、Consumer、金鑰、金鑰的存取策略 |
| 變更 | 建立、輪替、暫停、恢復、撤銷金鑰 |

### 3. AI 只能變更 Sandbox 的簽章金鑰

- 金鑰的環境不是 `Sandbox` 時，任何變更回 403 `AGENT_SANDBOX_ONLY`。
- 建立或輪替 Bearer 金鑰回 403 `AGENT_SIGNATURE_KEY_ONLY`。Bearer 金鑰的原文會出現在回應裡，也就會留在 AI 的對話紀錄。

兩項都在確認金鑰存在與歸屬之後、檢查狀態之前判定。建立時省略憑證類型者例外：實際類型要等 scope 檢查完才知道，所以在寫入資料前判定，可能先收到其他錯誤。

### 4. 稽核同時記錄本人與 AI

操作者仍是本人，另加選填欄位 `agent`，值為 AI 的 client。事件的 `actor` 同樣帶這個欄位。

### 5. AI 有自己的呼叫額度

以「本人＋AI」計算，與本人的額度分開，預設每分鐘 60 次、較重操作 10 次，由設定檔調整。

不在範圍：正式環境的變更與人工核准流程（第 2 階段）、MCP 伺服器、IP 白名單與限流、團隊與授權、稽核與告警的查詢。

---

## Rationale

### 為什麼用 client，而不是新角色

角色說明「這個人能做什麼」，AI 是「透過什麼工具做」。做成角色的話，會失去本人是誰與他的範圍。`client_id` 是標準存取權杖的欄位（RFC 9068），`azp` 是 OpenID Connect 的欄位，多數身分提供者會帶其中之一。

### 為什麼沒登記的 client 要拒絕

若把沒登記的當成人，新接上的 AI 工具就會拿到完整權限，而且不會有人發現。

### 為什麼連撤銷也限制在 Sandbox

被誘導的 AI 可以撤銷全部正式金鑰，使服務中斷。撤銷無法復原。

---

## Consequences

### Positive

- AI 出錯或被誘導時，影響限於 `Sandbox` 金鑰。
- 稽核可以查出哪些操作由哪個 AI 代為執行。

### Negative / Trade-offs

- 有人把自己的權杖直接貼給 AI 時，系統分辨不出來。
  - Mitigation: 管理介面不顯示權杖；`docs/sop/sop-02-identity-provider.md` 寫明不可這樣做。
- 身分提供者的權杖沒有 `client_id` 與 `azp` 時不能啟用。
  - Mitigation: 接上時依 SOP-02 先檢查權杖內容。沒有這兩個欄位時，啟用會使人員全部 401，不會誤放。
- 停用某個 AI 要改設定並重新部署。
  - Mitigation: 先在身分提供者停用該 client，再從清單移除；移除後它的權杖回 401。重新部署前，已簽發的權杖最長 1 小時到期，必要時強制登出本人。

- AI 可以在 `Sandbox` 先登記某把公鑰，使同租戶無法再用它。
  - Mitigation: 前提是 AI 知道那把公鑰；換一組金鑰對即可。

---

## Alternatives Considered

### Alternative A: 權杖交換（RFC 8693 的 `act`）

Rejected. 語意最完整，但許多身分提供者沒有支援或要另外購買。之後需要時可以加上，不影響本設計。

### Alternative B: 給 AI 一個系統帳號

Rejected. 稽核看不出代表誰，權限也無法跟著本人的離職或異動改變。

### Alternative C: 只在管理介面或提示中限制 AI

Rejected. AI 直接呼叫 API 時不受約束。

---

## Implementation Rules

1. 端點沒有標明開放時，AI 的請求一律拒絕；由測試核對開放清單與 Decision §2 相同。
2. AI 不得代表 `TenantAdmin`、`Consumer` 以外的角色。
3. AI 變更金鑰時，Handler 必須檢查環境；建立與輪替另檢查憑證類型。
4. 兩份清單都沒有設定時，權杖的接受與拒絕必須與之前相同。
5. 因為是 AI 而拒絕時，必須記安全事件。
6. 任何提案修改 1–5，必須先開新 ADR。
