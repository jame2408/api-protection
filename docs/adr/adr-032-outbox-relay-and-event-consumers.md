# Outbox Relay 與事件消費端：自有 outbox 表經 MassTransit 發佈至 RabbitMQ

> Lead-in：ADR-020 只落地了 outbox 寫入端，並明文要求首個消費端 BC 出現時另開 Relay ADR。Audit 與 Monitoring 即將成為消費端，本 ADR 補齊信封欄位、Relay、消費端契約與死信處理，並裁決背景服務的 DI scope 規則。

---

## Status

Accepted (2026-12-23)

- 兌現 `docs/adr/adr-020-outbox-minimal-event-publication.md` Implementation Rule 5 的後置項；該 ADR §1 欄位清單由本 ADR §1 擴充，§2 的收割機制不變。
- 修訂 `docs/adr/adr-001-tech-stack.md` §2「Outbox Pattern → MassTransit EF Core Outbox」一列：outbox 表用 ADR-020 自有表，MassTransit 只負責傳輸與消費。

同步項目（隨實作 commit 一起落地）：`docs/adr/adr-001-tech-stack.md` 該列加註指向本 ADR；`docs/design/context-integration-spec.md` §4.7 投影表補列 `KeyGracePeriodExpired`；`.claude/references/dotnet/di.rule.md` §C 與 `scripts/source-lint.sh` 的 scope 豁免加入背景服務；`docs/verification-matrix.md` 第 9c 列同步。

裁決依據：使用者 2026-12-22 以 /goal 指示「完成本專案開發，過程都自己決策」，委派協調者裁決。

---

## Context

### 現況

- `backend/src/Infrastructure/Persistence/OutboxMessage.cs` 註解：「Relay to a message broker, ProcessedAt lifecycle, and the version/correlationId/causationId envelope fields are explicitly out of scope until a Relay ADR lands」。
- `docs/detailed-design/audit-compliance.md` §3.1 要求信封提供 `tenantId`、`actor`、`aggregateType`、`correlationId`；目前 outbox 一個都沒有，INV-3（tenantId 必填）無從滿足。
- `docs/adr/adr-001-tech-stack.md` 指定 RabbitMQ + MassTransit，Rule 2 規定 BC 間非同步事件走 MassTransit。
- `scripts/source-lint.sh` 禁止 `backend/src/` 使用 `CreateScope`，只豁免 Middleware 與 `Program.cs`；而背景服務是 singleton，必須自建 scope 才能取得 `DbContext`。
- 兩個 System Agent Job handler（到期掃描、寬限期掃描）沒有 production 觸發者。

---

## Decision

### 1. Outbox 信封補齊

`OutboxMessages` 增加：`Sequence`（bigint identity）、`AggregateType`、`TenantId`、`Actor`（jsonb）、`CorrelationId`、`CausationId`、`Context`（jsonb：sourceIp／userAgent／requestId）、`Attempts`、`LastError`、`DeadLetteredAt`、`NextAttemptAt`。

- `Sequence` 同時作為發佈順序與信封的 `version`：同一 Aggregate 內遞增，但不保證連續。
- `TenantId` 在收割時取自 aggregate 自身的 `TenantId` 屬性。
- Actor 與環境資訊由 Infrastructure 的 singleton `IEventMetadataAccessor` 提供：HTTP 請求取自 claims 與 headers，背景工作取系統 actor。這只用於信封中繼資料；業務規則需要的 actor 仍依 ADR-024 §3 走顯式參數。

### 2. Relay 發佈單一信封訊息

```csharp
// SharedKernel/Contracts/Events/DomainEventEnvelope.cs
public sealed record DomainEventEnvelope(Guid EventId, string EventType, string AggregateId, string AggregateType,
    string? TenantId, DateTimeOffset OccurredAt, long Version, Guid CorrelationId, Guid? CausationId,
    EventActor Actor, EventContext Context, JsonElement Payload);
```

- `OutboxRelay`（Infrastructure）每輪在交易內先取 `pg_try_advisory_xact_lock`，取不到即跳過，確保多實例時同時只有一個在發佈；依 `Sequence` 取批次，逐筆 publish，成功設 `ProcessedAt`。預設輪詢間隔 1 秒。
- 發佈失敗遞增 `Attempts` 並停止該批，保住順序；下次嘗試時間 `NextAttemptAt` 指數退避（10 秒起、倍增），隊首未到期時整輪跳過；滿 5 次設 `DeadLetteredAt`，不再阻塞後續。

### 3. 消費端：Consumer 只是轉接，邏輯在 Handler

Audit 與 Monitoring 各有一個 `IConsumer<DomainEventEnvelope>`，在各自 `{BC}Module` 註冊，只負責呼叫該 BC 的 Handler。Handler 回傳失敗時 Consumer 丟例外，交由 MassTransit 重試，5 次後進 `_error` 佇列（即 DLQ）。Handler 以 `eventId` 去重。

### 4. 背景服務可自建 scope，但檔名受限

`backend/src/` 內 `*BackgroundService.cs` 列入 `CreateScope` 豁免。背景服務放 Infrastructure 或 Host，只做排程、scope、記錄，不含業務邏輯。

### 5. 測試形態

功能測試關閉所有背景服務（`BackgroundJobs:Enabled=false`），由 step 直接呼叫 Relay 或 Handler，保持確定性；另有至少一條測試走真正的 RabbitMQ 端到端。

### 6. 不在本 ADR 範圍

Validation Model 投影、L2 快取、Gateway 端的失效訂閱實作。失效訊號就是本 ADR 發佈的事件，Gateway 直接訂閱即可。

---

## Rationale

### 為什麼保留自有 outbox 而不換 MassTransit EF Outbox

所有既有事件場景都斷言 `OutboxMessages` 列；換表會重寫全部事件斷言，卻不增加任何保證。

### 為什麼用 MassTransit 8.x

8.x 是 Apache-2.0，且支援 net10.0；9.x 改為商業授權。版本固定在 8.x，升 9.x 需另行裁決。

### 為什麼 Relay 失敗時停止該批

integration spec §7.3 要求同一 Aggregate 保序。跳過失敗列會讓後面的事件先到。

---

## Consequences

### Positive

- 事件首次有真實消費者，Audit 與 Monitoring 可端到端驗證。
- 兩個孤兒 Job handler 有了 production 觸發者。

### Negative / Trade-offs

- MassTransit 8.x 不會有長期新功能。
  - Mitigation: Consumer 只是薄轉接，傳輸層可替換；NuGet audit gate 會在出現高危弱點時擋下 build。
- 輪詢帶來最多約一秒的延遲。
  - Mitigation: ADR-001 §4 的投遞目標是 5 秒內；安全性敏感的鎖定走同步呼叫，不經此路徑。
- 同時只有一個實例發佈，吞吐不隨實例數增加；隊首退避期間後續事件一併等待。
  - Mitigation: 目前負載遠低於單一實例上限；退避最長合計 150 秒，之後進死信即放行。
- 跨交易時 `Sequence` 的配號順序可能與提交順序不同。
  - Mitigation: 同一 Aggregate 的寫入彼此序列化；消費端以 eventId 去重，不依賴跨 Aggregate 順序。

---

## Alternatives Considered

### Alternative A: 行程內直接分派，不經 broker

Rejected. 較簡單，但違反 ADR-001 Rule 2，且 Gateway 節點無法訂閱快取失效事件。

### Alternative B: 直接使用 RabbitMQ.Client

Rejected. ADR-001 Rule 2 明文禁止，而且重試與死信要自己寫。

### Alternative C: 改用 MassTransit EF Core Outbox

Rejected. 需要重寫既有事件斷言與收割機制，理由見 Rationale。

### Alternative D: 在 SaveChanges 後同步發佈

Rejected. 重新引入 ADR-020 要消除的雙寫問題。

---

## Implementation Rules

1. 只有 `OutboxRelay` 可以發佈 `DomainEventEnvelope`；Handler 不得直接 publish。
2. 套件 `MassTransit.RabbitMQ` 固定在 8.x。
3. Consumer 不含業務邏輯；所有消費 Handler 以 `EventId` 去重。
4. 發佈或消費失敗滿 5 次進死信，並記錄 Error 等級日誌。
5. 信封與 payload 不得包含 `keyHash`、pepper 或金鑰明文。
6. `CreateScope` 在 `backend/src/` 只允許出現在 `*Middleware.cs`、`*BackgroundService.cs`、`Program.cs`。
7. **驗收**：

   ```bash
   git --no-pager grep -n 'IPublishEndpoint' -- backend/src/ ':!backend/src/Infrastructure/'
   # 預期 0 命中
   ```

8. 任何提案修改 1–7，必須先開新 ADR。
