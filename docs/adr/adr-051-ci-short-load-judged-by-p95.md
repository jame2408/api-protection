# CI 短負載改以 P95 判定

> Lead-in：ADR-050 的短負載以 P99 < 50ms 判定，合併後第一次在 `main` 執行就誤報。本 ADR 改用 P95 < 15ms：不受共用機器的短暫停頓影響，對整體變慢反而更敏感。

---

## Status

Accepted (2026-12-26)

- Decision §1 與 Implementation Rule 1、2 已由 `docs/adr/adr-053-ci-short-load-judged-by-medians.md` 取代；該 ADR 也更正了本文 Context 對停頓的描述。
- 修改：ADR-050 Decision §2 的門檻，由 P99 < 50ms 改為 P95 < 15ms。其餘不變，包括每請求成本、錯誤與丟棄 ≤ 0.1%。
- 同步項目：`perf/k6/plan.js`、`perf/k6/main.js`、`.github/workflows/perf.yml`、`docs/performance.md`、`docs/adr/README.md`、`docs/adr/adr-050-performance-gate-in-ci.md`（Status 註記）。

---

## Context

暖機 30 秒的設定在 GitHub 上對正常版跑了 15 次：

| | 14 次通過 | 1 次失敗（`main`） |
|---|---|---|
| P50 | 0.7–1.2ms | 0.9ms |
| P95 | 1.5–3.3ms | 2.5ms |
| P99 | 2.8–24.9ms | 108.4ms |

失敗那次絕大多數請求一樣快，錯誤為 0；資料庫等待取樣 11 筆中有 10 筆在寫交易日誌。300 RPS 量 30 秒共 9,000 個請求，只要一次約 0.3 秒的停頓，就有超過 1% 的請求變慢，P99 隨之跳升。

每次推送都執行的檢查若約 7% 會誤報，紅燈會被習慣性忽略。

---

## Decision

### 1. 短負載以 P95 < 15ms 判定

```js
// before
phase('steady', num('STEADY', 300), 30)            // p(99)<50
// after
phase('steady', num('STEADY', 300), 30, { p95: 15 })
```

P99 照樣列在摘要，只供參考。

### 2. 效能標準不變

ADR-017 Implementation Rule 6(c) 的 P99 < 50ms 仍是產品標準，由固定機器的量測（SOP-11）與上線後的告警判定。本 ADR 只改 CI。

---

## Rationale

CI 要抓的是「這次改動讓每個請求變慢」。整體變慢會同時推高 P95；機器停頓只影響少數請求。正常版的 P95 最高 3.3ms，15ms 留了四倍多的距離，而整體慢 15ms 就會被擋下，原本要慢到接近 50ms。

---

## Consequences

### Positive

- 誤報大幅減少，紅燈重新有意義。
- 抓得到的變慢幅度由約 50ms 縮小到約 15ms。

### Negative / Trade-offs

- 只影響不到 5% 請求的退步不會被擋。
  - Mitigation: 摘要仍列出 P99；熱路徑變更依 ADR-038 Rule 8 做 A/B；上線後有 P99 告警。

---

## Alternatives Considered

### Alternative A: 維持 P99，失敗時自動重跑

Rejected. 真正的偶發退步也會被重跑蓋掉，失敗時還要多等一倍時間。

### Alternative B: 放寬 P99 門檻

Rejected. 失敗那次是 108ms，要放到 150ms 以上才不誤報，那時已經抓不到什麼。

### Alternative C: 改用付費或自架的固定機器

Rejected. 公開版本庫不宜掛自架 runner（ADR-050 Alternative C）；為一項檢查付費不划算。

---

## Implementation Rules

1. `perf/k6/plan.js` 的 `gate` 以 P95 < 15ms 判定，其他情境仍以 P99 判定。
2. 調整這個門檻時，附上至少 10 次正常版在 GitHub 上的數據。
3. **驗收**：

   ```bash
   grep -n 'p95: 15' perf/k6/plan.js
   # 預期：1 筆
   ```

4. 任何提案修改 1–3，必須先開新 ADR。
