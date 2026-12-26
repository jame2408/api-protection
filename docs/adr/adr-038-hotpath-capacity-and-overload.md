# 驗證熱路徑的容量與超載行為

> Lead-in：上線前的壓力測試發現，單一 API 副本在約 600 RPS 就可能超過 P99 50ms，超載時會用光 PostgreSQL 連線並讓所有呼叫端一起等待。本 ADR 固化修正後的作法：一次往返讀齊、不快取、連線與併發都有上限、背景工作不得獨占行程資源。

---

## Status

Accepted (2026-12-24)

- 同步項目（同 commit）：`docs/operations.md`「容量與超載」、`docs/design/api-spec.md` §2.2 `SERVICE_UNAVAILABLE`、`docs/detailed-design/monitoring-detection.md` §4.2、`docs/performance.md`。
- 2026-12-26 註記：Implementation Rule 1 與 10 的往返次數由 CI 檢查，見 `docs/adr/adr-050-performance-gate-in-ci.md`。
- 2026-12-26 註記：每副本 CPU 由 1 顆改為 2 顆，見 `docs/adr/adr-052-api-cpu-headroom.md`。

---

## Context

### 現況

量測環境與方法見 `docs/performance.md`。單一副本（1 CPU、512 MiB，同 `deploy/k8s/base/api-deployment.yaml`），Bearer 流量：

- `appsettings.json` 只壓低 `Microsoft.AspNetCore` 的日誌等級，EF Core 因此把每個 SQL 以 Information 寫到 stdout。
- `ValidateKeyHandler` 每次成功驗證依序查金鑰、policy、scope 簽章要求，三次往返。
- `EvaluateDetectionRulesHandler` 每 10 秒把每把活躍金鑰在窗口內的全部嘗試讀回行程解析。這段工作集中用完 CPU 配額，同一行程的驗證請求跟著停頓。
- `RedisUsageMetricsStore` 固定保留 24 小時明細，約 210 bytes／筆：1,000 RPS 需要約 18 GB。
- 每次查詢都由 PostgreSQL 重新解析與規劃，歸還連線時再送一次 `DISCARD ALL`：4 個副本在 5,200 RPS 就用滿 4 核的資料庫。
- `ProcessAuditExportsHandler` 把一次匯出（上限 10 萬筆）整份組在記憶體，3 萬筆就多用約 240 MB。
- `ValidationTelemetryWriter` 累加每分鐘用量時沒有固定順序，多副本互相死結，被選為犧牲者的整批遙測遺失。
- 連線池沿用驅動程式預設 100，等於 PostgreSQL `max_connections` 的預設值。
- 沒有併發上限：到達率超過處理能力後，每個請求都排隊到呼叫端逾時。

### 易混淆概念釐清

| 概念 | 是什麼 | 本 ADR 是否規範 |
|---|---|---|
| 超載保護 | 單一副本處理不了時快速拒絕 | ✅ |
| 速率限制 | 每把金鑰的配額（`rateLimitConfig`），由 Gateway 執行 | ❌ |
| 邊緣快取 | Gateway 快取 validate-key 回應 | ❌（ADR-029 §4） |

---

## Decision

### 1. 一次往返讀齊，不快取

`IKeyValidationReader` 以一個預先編譯的查詢取得金鑰、policy 與 scope 是否要求簽章。系統內不快取這份資料，撤銷從下一個請求起生效。

```csharp
// before：GetByKeyHashAsync → EvaluateAsync → AnyRequiresSignatureAsync
// after
var view = await reader.FindByHashAsync(computedHash, command.SourceIp, cancel);
```

跨 BC 的 join 只存在於 Infrastructure；IP 白名單的判定仍由 AccessPolicy 執行，而且在驗章之後才執行（`IAccessPolicyRules`），回應時間不透露 keyid 是否存在（ADR-037）。scope 的簽章要求以 registry 主鍵查詢，成本不隨登記的 scope 數成長。

### 2. 每個副本的資料庫連線有上限，常用敘述只規劃一次

`Database:MaxPoolSize`（預設 30）與連線字串的 `Maximum Pool Size` 取較小者。`Database:MaxAutoPrepare`（預設 20）讓驅動程式自動備妥常用敘述，並停用歸還連線時的重置：程式不使用 session 層級的狀態，而有已備妥的敘述時，重置是每次歸還都要送的一串指令。`Database:MaxPoolSize` 不得低於 20，每個背景工作同時用兩條連線。

每條連線帶上伺服器端的 TCP keepalive 設定，約 30 秒內清掉當機副本的連線。預設約兩小時：期間連線名額與交易級鎖都不釋放，只容許單一副本執行的背景工作會停住。

### 3. 超過併發上限立即回 503

`ValidationLoad:MaxConcurrentRequests`（預設 512）限制單一副本同時處理的 validate-key，超出者在認證與讀取 body 之前回 503 `SERVICE_UNAVAILABLE`、附 `Retry-After: 1`，不排隊、不寫日誌，只累加指標 `apikeymgmt.validation.shed`。被拒的請求沒有消耗 nonce，同一個簽章可以重送。

### 4. 偵測引擎只取次數，明細依規則保留

失敗的嘗試另存一個 Sorted Set，次數類指標以 `ZCOUNT` 批次取得，不讀回明細。明細保留到啟用中規則的最長窗口再加 1 分鐘（每 30 秒重讀一次規則），介於 15 分鐘與 `Telemetry:Retention` 之間。金鑰的明細達筆數上限時，失敗數從留下的最舊一筆起算，失敗率不因裁切而偏高。`GEO_DISTANCE` 取決於先後與來源 IP，仍讀明細。

### 5. 日誌量不隨流量成長

`Microsoft.EntityFrameworkCore.Database.Command` 設為 `Warning`，失敗的敘述仍會記錄。資料庫暫時性錯誤（連線失敗、逾時、死結等）回 503，每個副本對每種錯誤每 10 秒最多記一筆，附上 SQLSTATE、端點與未記錄的筆數。

### 6. 背景工作分批、不進大型物件堆積（LOH），多副本以固定順序寫入

背景工作與驗證共用行程：LOH 配置（單一物件 ≥ 85,000 bytes）會觸發 gen2 GC。隨資料量成長的結果一律串流或分頁讀取：

- 稽核匯出每次讀 500 筆、頁間暫停，內容切成最多 24,000 字元一段（`AuditExportChunks`）。每次嘗試寫自己的檔案，完成時工作記下檔案與段數，同時執行或中斷的嘗試不會混在一起。
- 下載時每段一次短查詢，送出期間不占用資料庫連線；缺段時中斷連線，不送出看似完整的檔案。
- 活躍金鑰以 `ZSCAN`、嘗試明細以分頁讀取；基線計算只保留有流量的分鐘。
- 多列 upsert 一律依主鍵排序。

### 7. 以啟動後與日常的延遲穩定優先於極限吞吐

映像檔以 ReadyToRun 預先編譯，並關閉動態 PGO（`TieredPGO=false`）。動態 PGO 在啟動後數分鐘內重新編譯熱點方法，與請求爭搶 1 CPU 的配額：啟動後 20–50 秒、1,900 RPS 的 P99 由 33.5ms 降為 14.7ms，簽章容量增加 25%；代價是接近 Bearer 極限（4,578 RPS）時 P99 較高、P50 多約 0.05ms。

---

## Rationale

### 為什麼不加短時間的快取

一次往返後，單一副本的容量已遠高於門檻。快取能再省一次索引查找，代價是撤銷延後生效，不值得交換。

### 為什麼拒絕而不是排隊

呼叫端是等著放行請求的 Gateway。排隊只會讓所有請求一起變慢直到逾時，已逾時的請求仍佔用處理能力。快速拒絕讓收下的請求維持正常延遲，流量回落後不必先消化積壓。

### 為什麼上限是 512

CPU 配額造成的停頓可達約 100ms，正常負載下會瞬間累積數百個請求。128 在容量以內就會誤拒；512 在停頓時不會碰到，真正超載時最長等待仍在數百毫秒以內。

---

## Consequences

### Positive

- 相同資源下容量提升，P99 不再隨偵測週期突增。
- 超載時的失敗方式可預期，且不波及共用資料庫的其他副本與背景工作。
- Redis 用量由規則窗口決定，不再隨 24 小時流量成長。

### Negative / Trade-offs

- 新啟用一條比現有規則更長窗口的規則時，頭一段時間的歷史不完整。
  - Mitigation: 維護者可先把 `Telemetry:Retention` 視為上限規劃記憶體；明細會在一個窗口的時間內補滿。
- 啟用 `GEO_DISTANCE` 規則後，偵測成本仍與流量成正比。
  - Mitigation: `docs/operations.md` 註明，窗口應設短。
- 資料庫前面的連線池代理必須支援 prepared statement。
  - Mitigation: `Database:MaxAutoPrepare=0` 可停用，並恢復連線重置。
- 呼叫端必須處理 503。
  - Mitigation: api-spec 註明可在 `Retry-After` 後以原請求重送；Gateway 無法取得結果時一律拒絕放行。

---

## Alternatives Considered

### Alternative A: 在行程內快取金鑰數秒

Rejected. 撤銷會延後生效，多副本間也不一致；目前容量不需要。

### Alternative B: 用 ASP.NET Core RateLimiter middleware 設定端點政策

Rejected. 拒絕時要輸出本專案的錯誤信封與指標，仍得自寫回呼；對單一端點套一個 `ConcurrencyLimiter` 更直接。

### Alternative C: 只加大連線池與 CPU

Rejected. 只把失效點往後移；超載時的失敗方式不變，而且多個副本會更快用光 `max_connections`。

### Alternative D: 把偵測引擎移到獨立部署

Rejected. 工作量本身是不必要的，移走只是換地方花費；多一個部署單位也增加維運成本。

---

## Implementation Rules

1. validate-key 的資料只經 `IKeyValidationReader` 讀取；Bearer 路徑一次往返，簽章路徑另加一次 nonce 寫入。
2. 金鑰狀態、policy 與簽章要求不得在系統內快取。
3. 每個副本的連線上限乘以最大副本數（含滾動更新多出的副本），須小於 PostgreSQL 的 `max_connections`。
4. 超過併發上限的請求在認證之前拒絕，不寫日誌、不消耗 nonce。
5. 偵測引擎的次數類指標不得讀回明細。
6. 程式不得改動資料庫 session 層級的狀態（`SET`、session 級 advisory lock、`LISTEN`、暫存表）；需要時用交易級（`scripts/source-lint.sh` 檢查）。
7. 背景工作不得把筆數隨資料量成長的結果整份放在記憶體；多列 upsert 依主鍵排序後寫入。
   `perf/run.sh allocations` 的報告中，本專案的程式不得出現 LOH 配置（唯一例外：管理 API 收到超過 85,000 bytes 的 request body，上限 1 MiB）。
8. 變更熱路徑時以 `perf/run.sh` 與 `perf/compare.sh` 前後各量三次，差異不大於離散程度即不採用。
9. 當機副本的連線與鎖須在一分鐘內釋放；`deploy/k8s/verify-local.sh` 的 `check_takeover` 驗證。
10. **驗收**：

   ```bash
   perf/run.sh cost    # bearer 1 次往返、signature 2 次往返
   ```

11. 任何提案修改 1–10，必須先開新 ADR。
