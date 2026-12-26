# 效能門檻進 CI：每請求成本嚴格把關，延遲只抓明顯變慢

> Lead-in：validate-key 的效能是硬指標，但原本只靠人記得手動量測。本 ADR 把不受機器影響的每請求成本，以及一段短負載，放進 CI；容量仍在固定機器上量。

---

## Status

Accepted (2026-12-26)

- 部分修改：Decision §2 的延遲門檻改為 P95 < 15ms，見 `docs/adr/adr-051-ci-short-load-judged-by-p95.md`。
- 補充：ADR-038 Implementation Rule 1 與 Rule 10 的往返次數改由 CI 檢查；Rule 8 的前後量測不變。ADR-017 Implementation Rule 6(c) 的 smoke 仍為手動。
- 同步項目：`.github/workflows/perf.yml`、`perf/run.sh`、`perf/lib/perf.py`、`perf/k6/plan.js`、`perf/tool/Program.cs`、`perf/docker-compose.perf.yml`、`docs/performance.md`、`docs/verification-matrix.md`、`docs/sop/sop-11-capacity-check.md`、`docs/adr/README.md`、`docs/adr/adr-038-hotpath-capacity-and-overload.md`（Status 註記）。

---

## Context

- ADR-038 規定 Bearer 路徑一次往返、簽章兩次，驗收指令是 `perf/run.sh cost`，但它只印數字，超過也不會失敗，而且要有人記得跑。
- Dependabot 每週開 PR，其中包含 Npgsql、EF Core 等熱路徑套件。2026-12-26 合併一批升版後沒有任何檢查會發現效能退步；事後以 A/B 補測才確認沒有變慢。
- 共用的 CI 機器雜訊大。第一次在 GitHub 上執行時，正常版本在暖機 15 秒後的 P99 是 72ms，而 P50 只有 1.4ms。

### 易混淆概念釐清

| 概念 | 是什麼 | 本 ADR 是否規範 |
|---|---|---|
| 每請求成本 | 資料庫往返、Redis 指令、記憶體配置 | ✅ CI，嚴格 |
| 短負載 | 遠低於容量的固定流量，看 P99 與錯誤 | ✅ CI，只抓明顯變慢或壞掉 |
| 容量 | 可持續的最高 RPS、超載、停機、長時間運行 | ❌ 依 SOP-11 在固定機器上量 |

---

## Decision

### 1. 每請求成本超過上限就失敗

```text
before：perf/run.sh cost → 印出數字，exit 0
after ：perf/run.sh cost → 超過 COST_LIMITS，或沒有量到，exit 1
```

上限寫在 `perf/lib/perf.py` 的 `COST_LIMITS`：往返次數等於 ADR-038 的規定，配置約為實測值多一成。

### 2. 短負載：300 RPS、暖機 30 秒、量 30 秒

門檻沿用 P99 < 50ms、錯誤與丟棄 ≤ 0.1%。

### 3. 兩者是平行的工作，只在可能影響效能的檔案有改動時執行

```yaml
paths: [backend/src/**, backend/Dockerfile, backend/Directory.*.props, global.json, perf/**]
```

### 4. 刻意讓成本變高時，在同一個 PR 改上限

先依 ADR-038 Rule 8 做 A/B，再改 `COST_LIMITS`，commit 寫明原因與量測結果。

---

## Rationale

### 為什麼以次數為主，而不是延遲

故意多一次資料庫往返、多配置 16 KB 的版本，P99 是 3.8ms 與 3.4ms，和正常版的 3.3–3.8ms 分不出來，用次數卻一眼可見。次數也不受機器影響：正常版 Bearer 的配置在本機是 46,964–47,007 bytes，在 GitHub 上是 46,950–47,012 bytes。

### 為什麼還要短負載

每請求多 60ms 不會改變往返次數，要靠延遲才看得出來。GitHub 上 5 台機器共 13 次，正常版的 P99 是 2.8–19.6ms，離 50ms 有足夠距離。

### 為什麼不在 CI 量容量

固定機器上同一版本的可持續 RPS 也會差一階（`docs/performance.md`），在共用機器上更無法判定。

---

## Consequences

### Positive

- 套件升版或改動熱路徑時，往返變多、配置變大、明顯變慢會在合併前被發現。
- 量測環境少建一個 image，手動執行也變快。

### Negative / Trade-offs

- 相關改動多兩個工作，約 2 分 35 秒與 3 分 20 秒；整條 pipeline 由約 3 分鐘變成約 3 分 20 秒。
  - Mitigation: 與其他工作平行，仍在 ADR-049 的四分鐘內；無關的改動不觸發。
- 機器特別慢時，短負載可能誤報。
  - Mitigation: 重跑一次；反覆發生時先查原因並累積數據，不直接放寬門檻。
- 小幅變慢（例如 5ms）抓不到。
  - Mitigation: 熱路徑變更仍須依 ADR-038 Rule 8 做 A/B；上線後由 `deploy/monitoring/prometheus-rules.yaml` 的 P99 告警補上。

---

## Alternatives Considered

### Alternative A: 維持手動

Rejected. 2026-12-26 的升版合併時沒有人量，證明只靠記得不可靠。

### Alternative B: 在 CI 比較新舊兩版的容量

Rejected. 每次至少要三輪交錯，超過四分鐘，而且在共用機器上判定不了。

### Alternative C: 每週排程跑完整負載測試

Rejected. 需要固定而閒置的機器。公開版本庫不宜掛自架 runner：外部 PR 可能在上面執行程式。等有測試環境再評估。

### Alternative D: 把往返次數寫成功能測試

Rejected. 較快，但量的是測試行程，不是正式的 image 與設定；記憶體配置也會混入測試用戶端與同時執行的其他測試。

---

## Implementation Rules

1. `.github/workflows/perf.yml` 在 PR 與推上 `main` 時執行 `cost` 與 `gate`，觸發路徑涵蓋後端程式、套件、.NET 版本與 `perf/`。
2. `cost` 超過 `COST_LIMITS`、沒有取樣結果或取樣時間不夠時，必須以非 0 結束。
3. 放寬 `COST_LIMITS` 的 commit 必須寫明原因與 A/B 結果。
4. 不得以 CI 的數字宣稱容量。
5. **驗收**：

   ```bash
   perf/run.sh cost,gate
   # 預期：exit 0；bearer 1 次往返、signature 2 次往返
   ```

6. 任何提案修改 1–5，必須先開新 ADR。
