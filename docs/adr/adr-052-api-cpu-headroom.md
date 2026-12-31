# API 每副本給 2 顆 CPU

> Lead-in：1 顆 CPU 時，單一副本在 3,125 RPS 平均已用約 80%，剛啟動或背景工作一搶 CPU，驗證請求就排隊。本 ADR 把上限調為 2 顆、保留量調為 1 顆，並據此更新容量規劃值。

---

## Status

Accepted (2026-12-26)

- 部分取代：Decision §2 的每副本 5,000 RPS 由 `docs/adr/adr-055-retire-p256-use-p384.md` 改為 2,000，因為改用 P-384 後驗章變慢。CPU 設定不變。
- 補充：ADR-038 Decision §6，寫入 Redis 的用量與 EF 存檔也分批，不進 LOH。ADR-038 Alternative C（只加大連線池與 CPU）的拒絕理由仍成立：當時每請求成本與超載行為未處理，現在兩者都已處理。
- 同步項目：`deploy/k8s/base/api-deployment.yaml`、`perf/docker-compose.perf.yml`、`backend/src/Infrastructure/InfrastructureModule.cs`、`backend/src/Infrastructure/Telemetry/RedisUsageMetricsStore.cs`、`docs/performance.md`、`docs/operations.md`、`docs/sop/sop-11-capacity-check.md`、`docs/adr/README.md`、`tasks/todo.md`、`tasks/checkpoint.md`。

---

## Context

```yaml
# deploy/k8s/base/api-deployment.yaml
requests: { cpu: 100m }
limits:   { cpu: "1" }
```

同一版本在 3,125 RPS 時過時不過。以 50ms 取樣節流、逐次記錄垃圾回收後，在 3,125 RPS 每種設定跑 6 段、各 30 秒：

| 設定 | 沒過的段 | 暖機後 ≥ 50ms 的請求 |
|---|---|---|
| 1 顆 CPU（3 輪） | 2、1、4 | 1,644、1,142、3,828 |
| 1 顆，停用偵測引擎（2 輪） | 1、1 | 663、708 |
| 綁定一顆核心、不設配額 | 2 | 未統計 |
| 2 顆 CPU | 0，P99 最差 2.4ms | 0 |

- 停頓發生時 API 的 CPU 都用滿；綁定一顆核心沒有配額節流，一樣停頓，所以原因是 CPU 不夠，不是限制方式。
- 每 10 秒一次的飆高來自偵測引擎，它對每把活躍金鑰送兩個 Redis 指令。

---

## Decision

### 1. API 容器的 CPU 上限 2 顆、保留 1 顆

```yaml
# after
requests: { cpu: "1" }
limits:   { cpu: "2" }
```

記憶體維持 512 MiB，`ValidationLoad:MaxConcurrentRequests` 維持 512。

### 2. 容量以每副本 5,000 RPS 規劃

約為測得上限 9,537 RPS 的一半。前提是資料庫夠大：單一副本跑滿時，PostgreSQL 用掉將近 2 顆 CPU。

### 3. 一次送出的資料有上限

EF 一個 SQL 指令最多 50 筆；用量每 50 筆寫一次 Redis。原本告警很多或流量高時，單一字串或緩衝會超過 85,000 bytes，違反 ADR-038 Implementation Rule 7。

不在範圍：副本數、自動擴縮、資料庫規格。

---

## Rationale

### 為什麼加 CPU，而不是加副本

加副本能分攤流量，但每個副本仍只有 1 顆，剛啟動與背景工作的瞬間照樣用滿。2 顆讓這些工作有地方跑，啟動後第一個 30 秒的 P99 由 64 至 205ms 降到 2.2ms。

### 為什麼不改偵測引擎

試過分批之間讓出時間，各量三次。2 顆 CPU 時所有指標都在誤差內；1 顆時慢請求中位數由 1,644 降到 756，但基準三次的差距就有 2,686。依 ADR-038 Implementation Rule 8 不採用。

### 為什麼保留量是 1 顆

100m 會讓排程器把太多 Pod 放到同一節點，流量高時誰都拿不到需要的 CPU。

---

## Consequences

### Positive

- 單一副本可持續容量由約 3,125 提高到 9,537 RPS（六次相同），兩個副本至少 12,500 RPS（三次都到階梯頂端）。
- 滾動更新的新副本不再有明顯的慢啟動。

### Negative / Trade-offs

- 預設兩個副本共要保留 2 顆 CPU，原本 0.2 顆；滾動更新期間再多一個副本。
  - Mitigation: 節點較小且流量低時，在 overlay 調低 `requests`；不要調低 `limits`。
- 副本變快，資料庫會先成為瓶頸。
  - Mitigation: SOP-11 要求以實際資料庫規格驗證；副本數不可只用 RPS 相除就定案。

---

## Alternatives Considered

### Alternative A: 維持 1 顆，加大垃圾回收的年輕代

Rejected. `DOTNET_GCgen0size` 32 MB 讓回收由約 7,000 次降到 1,000 次，但慢請求仍有 1,110 個，仍有一段沒過。

### Alternative B: 只設保留量、不設上限

Rejected. 同節點的其他服務會被擠壓，容量也無法預期。

### Alternative C: 把背景工作移到獨立部署

Rejected. 與 ADR-038 Alternative D 相同：多一個部署單位，剛啟動的停頓也不會消失。

---

## Implementation Rules

1. `deploy/k8s/base/api-deployment.yaml` 的 API 容器 CPU 上限不低於 2 顆。
2. `perf/docker-compose.perf.yml` 的預設 CPU 與部署設定一致。
3. EF 的 `MaxBatchSize` 不高於 50；`SaveBatchTests` 驗證 500 筆存檔的每個指令小於 85,000 bytes。
4. 調整每副本的規劃值前，單一副本與兩個副本各量三次。
5. **驗收**：

   ```bash
   kubectl kustomize deploy/k8s/overlays/example | grep -A6 'limits:' | grep 'cpu: "2"'
   # 預期：1 筆
   ```

6. 任何提案修改 1–5，必須先開新 ADR。
