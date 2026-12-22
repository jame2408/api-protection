# Control Plane 收尾：查詢端點場景解凍、租戶授權邊界、並行衝突語意

> Lead-in：`api-spec.md` 已定義但從未有場景的查詢端點，加上 ADR-024 後置的租戶隔離，是 control plane 可上線前的最後缺口。本 ADR 依 ADR-030 §4 的判準逐案解除這兩類場景的凍結，並裁決並行寫入衝突在 HTTP 邊界的語意。

---

## Status

Accepted (2026-12-23)

- 依 `docs/adr/adr-030-discovery-freeze-scoped-lift.md` §4「逐案另開 ADR」解除本 ADR §1 所列範圍。
- 修訂 `docs/adr/adr-003-error-handling-and-cross-bc-contracts.md` §1 中「DB exception 一律轉 5xx」的 HTTP 映射部分（見 §3）；Repository 不 catch 的規則不變。
- `docs/adr/adr-024-control-plane-jwt-auth-and-actor-propagation.md` Implementation Rules 6（後置項不得出現半成品）由本 ADR 一次完整兌現：角色授權、IDOR 交叉驗證與 401/403 信封同批落地。

同步項目：`tasks/bdd-backlog.md` 檔頭的凍結句補列本 ADR（`CLAUDE.md` 的凍結句已指向 ADR-030，本 ADR 由該處銜接，不另改）；`docs/design/api-spec.md` §2.1 補授權判定規則。

裁決依據：使用者 2026-12-22 以 /goal 指示「完成本專案開發，過程都自己決策」，委派協調者裁決。

---

## Context

### 現況

- `docs/design/api-spec.md` §5 對照表標為「✅ 外部暴露」的 GetTenant、ListConsumers、GetConsumer、GetKey、ListKeysByConsumer、GetPolicy、ListRules、ListAlerts，在 `docs/bdd/` 沒有任何場景，也沒有實作。
- `docs/design/api-spec.md` §2.1：「TenantId 取自 URL path 並與 JWT claims 交叉驗證，防止 IDOR。」實際上沒有任何程式碼做這件事；`CreateApiKeyEndpoint` 與 `RevokeKeyEndpoint` 只要求已認證，不檢查角色。
- `docs/adr/adr-024-control-plane-jwt-auth-and-actor-propagation.md` 把角色授權與 IDOR 後置，理由是當時沒有場景。
- `CreateApiKeyHandler` 的 Active 數量上限與名稱唯一性檢查是先查後寫，並行請求可以同時通過；聚合沒有並行控制，兩個同時的狀態轉換會互相覆蓋。

---

## Decision

### 1. 解除凍結的範圍

僅限：(a) 上述八個查詢端點；(b) `api-spec.md` §2.1 與各端點 Authorization 列的授權拒絕；(c) 並行衝突。每條場景都必須指回具體條目。

### 2. 授權判定規則

1. 角色以各端點的 Authorization 列為準；§2.1 的前綴表只是概覽。PlatformAdmin 額外可存取所有 `/tenants/*`。
2. 路徑含 `{tenantId}` 時，TenantAdmin 與 Consumer 的 `tenantId` claim 必須相符，否則 403 `FORBIDDEN`。這由 SharedWeb 的 endpoint filter 統一執行，不逐端點手寫。
3. Consumer 的「限自身」：路徑含 `{consumerId}` 時比對 claim；路徑只有 `{keyId}` 時由 Handler 比對金鑰擁有者。缺少 claim 一律拒絕。

```csharp
// after：租戶群組一次掛上
app.MapGroup("/api/v1/tenants/{tenantId}").AddEndpointFilter<TenantScopeFilter>();
```

### 3. 並行衝突回 409，不回 500

- `ApiKey` 以 PostgreSQL `xmin` 作樂觀並行權杖。
- 名稱唯一性由資料庫唯一索引保證；Active 數量上限用交易級 advisory lock 序列化同一 Consumer＋Environment 的建立。
- `UnhandledExceptionMiddleware` 把並行衝突與唯一鍵衝突映射為 409 `CONFLICT` 信封，其餘例外仍是 500。Repository 仍不 catch。

### 4. 不在本 ADR 範圍

role-management／Team Access（ADR-027 及其未決題）、外部 IdP、mTLS、Validation Model 投影。

---

## Rationale

### 為什麼租戶檢查用 filter 而不是寫進 Handler

每個租戶端點都需要，逐一手寫必然有人漏掉；集中掛在路由群組上，新端點預設就受保護。

### 為什麼 403 而不是 404

跨租戶請求在觸及資源前就被拒絕，回應與資源是否存在無關，不會洩漏資訊。

### 為什麼衝突映射放在 HTTP 邊界

ADR-003 讓 Repository 不翻譯例外。並行衝突是呼叫端可重試的情況，回 500 會誤導呼叫端與告警。

---

## Consequences

### Positive

- 關閉跨租戶存取漏洞，control plane 的契約與實作一致。
- 並行請求不再能突破金鑰上限或覆蓋撤銷。

### Negative / Trade-offs

- 既有場景的預設 actor 是 SecurityAdmin，角色收緊後部分 step 必須改用符合場景措辭的 token。
  - Mitigation: 只改 token 發放，不動場景文字與斷言。
- advisory lock 讓同一 Consumer 的並行建立變成排隊。
  - Mitigation: 建立金鑰是低頻操作，鎖只在該交易期間持有。

---

## Alternatives Considered

### Alternative A: 維持後置，等待真實事故

Rejected. 這是已知的跨租戶存取漏洞，且規格早已明文要求。

### Alternative B: 用 Serializable 隔離層級處理上限競態

Rejected. 需要在每個呼叫端加重試迴圈；advisory lock 範圍更小、行為更可預測。

### Alternative C: 在每個 Handler 比對租戶

Rejected. 見 Rationale，漏掉一個端點就是漏洞。

---

## Implementation Rules

1. `/api/v1/tenants/{tenantId}` 下的端點一律掛在帶 `TenantScopeFilter` 的群組。
2. 所有 `/api/v1/` 端點都有明確的角色 policy，不得只有 `RequireAuthorization()`。
3. 並行與唯一鍵衝突回 409 `CONFLICT`；Repository 不 catch。
4. **驗收**：

   ```bash
   git --no-pager grep -n -F '.RequireAuthorization()' -- backend/src/
   # 預期 0 命中
   ```

5. 任何提案修改 1–4，必須先開新 ADR。
