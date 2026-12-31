# CI 短負載改以各類型的中位數判定

> Lead-in：ADR-051 以整體 P95 判定短負載，但 GitHub 的共用機器會整分鐘反覆停頓，P95 仍會誤報，也看不出是哪一類請求變慢。本 ADR 改看各類型請求的中位數，尾端只列出並警告。

---

## Status

Accepted (2026-12-26)

- 取代：ADR-051 Decision §1（P95 < 15ms）、Implementation Rule 1 與 2。產品標準 P99 < 50ms 不變。
- 2026-12-27 依 Implementation Rule 3 收緊（20 次、跨 2 天）：signature 的 P50 由 6ms 改為 4.4ms，bearer 的 P80 由 8ms 改為 3.5ms；其餘依公式比現值寬，維持不變。Decision §1 的表格是初值，現值見 `perf/k6/plan.js`，數據見 `docs/performance.md`「CI 門檻」。signature 的 P80 與每請求 CPU 維持只列出。
- 部分取代：signature 的 P50 上限由 `docs/adr/adr-056-ci-signature-p50-limit-for-p384.md` 改為 6ms，因為改用 P-384 後驗章變慢。
- 更正：ADR-051 Context 把失敗歸因於「一次約 0.3 秒的停頓」；紀錄顯示停頓在 60 秒內反覆發生，暖機段也一樣。
- 同步項目：`perf/k6/plan.js`、`perf/k6/main.js`、`perf/lib/perf.py`、`perf/docker-compose.perf.yml`、`.github/workflows/perf.yml`、`docs/performance.md`、`docs/adr/README.md`、`docs/adr/adr-051-ci-short-load-judged-by-p95.md`（Status 註記）。

---

## Context

正常版在 GitHub 上跑 32 次，P50 都在 0.7–1.3ms；PR #15 有一次 P95 28.6ms、P99 154.6ms、15 個請求沒送出，同一個 commit 換機器後是 1.7ms、2.3ms、0。同一時段再各跑 6 次，新舊版全部通過。

- 停頓持續整分鐘，在同一台機器上重複量測或分段都躲不掉。
- 壓測已依類型記錄延遲，門檻卻只看合計：scope 不足只占 5%，變慢再多都可能不被發現。
- 失敗後原始資料沒有保留，無法查原因。
- 量測環境自己製造干擾：RabbitMQ 的健康檢查每 3 秒啟動一個 Erlang VM；k6 在量測中途才補 VU，「沒送出」量到的有一部分是產生器。

---

## Decision

### 1. 必過的項目

| 項目 | 上限 |
|---|---|
| bearer、invalid、scope 的 P50 | 3ms |
| signature 的 P50 | 6ms |
| bearer 的 P80 | 8ms |
| 錯誤 | 0.1% |
| 沒送出的請求 | 1%，只限 `gate`；其他情境維持 0.1% |

```js
// before
phase('steady', 300, 30, { p95: 15 })
// after
phase('steady', 300, 30, { dropRate: 0.01, byType: { bearer: ['med<3', 'p(80)<8'], signature: ['med<6'], ... } })
```

### 2. 只列出、不擋的項目

整體 P95 與 P99、signature 的 P80、API 每請求 CPU 時間。P95 ≥ 15ms 或 P99 ≥ 50ms 時發出警告；改到驗證路徑的 PR 帶著警告時，合併前要附 ADR-038 Implementation Rule 8 的前後量測。

### 3. 保留原始資料 30 天，並減少量測環境的干擾

RabbitMQ 啟動完成後不再頻繁檢查；`gate` 的 VU 一開始就備滿。

---

## Rationale

### 為什麼是中位數

中位數要超過一半的請求受影響才會動，停頓推不動它，而整體慢 2ms 就看得到，P95 要約 13ms。分類型才看得到只有某一類變慢。

### 為什麼 bearer 加 P80，signature 不加

P80 補上「一部分請求變慢」。簽章每次都要寫資料庫，最容易受機器磁碟拖累，它的尾端也就最容易誤報，先累積數據再決定。

### 為什麼尾端不擋

尾端取決於機器當時的狀況。固定機器的量測與上線後的告警才判定得了。

---

## Consequences

### Positive

- 門檻對整體變慢更敏感，同時不受停頓影響，紅燈能指出是哪一類請求。
- 失敗後有資料可查。

### Negative / Trade-offs

- 抓不到約 2ms 以內的變慢、少於兩成 bearer 請求的變慢，以及高流量才出現的問題。
  - Mitigation: 每請求成本檢查往返與配置；尾端警告；SOP-11；上線後的 P99 告警。
- 上限是初值，樣本集中在同一天。
  - Mitigation: 依 Implementation Rule 3 累積後收緊。

---

## Alternatives Considered

### Alternative A: 整體 P80 < 5ms

Rejected. 只有簽章變慢時，要八成以上的簽章請求受影響才看得到。

### Alternative B: 在兩台機器上跑，任一台通過即可

Rejected. 多一個彙總步驟，只換到「某類型中不到兩成的請求變慢」這一小塊；兩台是否獨立也未驗證。

### Alternative C: 同一台機器上比較新舊兩版

Rejected. 要多建一個 image 並交錯多輪，超過四分鐘；含 migration 的改動舊版對不上資料表。

### Alternative D: 刪掉短負載，只留每請求成本

Rejected. 會失去持續混合流量下的錯誤檢查，也抓不到不增加往返與配置的變慢。

---

## Implementation Rules

1. `perf/k6/plan.js` 的 `gate` 依 Decision §1 判定；其他情境仍以 P99 < 50ms 與 0.1% 判定。
2. `.github/workflows/perf.yml` 不論成敗都上傳原始資料。
3. 正常版在 GitHub 上滿 20 次、跨至少 2 天後收緊上限：取「最大值的 2 倍」與「最大值加 2ms」的較大者。只能收緊；放寬要先開新 ADR 並附數據。
4. **驗收**：

   ```bash
   perf/run.sh gate
   # 預期：exit 0；摘要列出四類請求的 P50 與 P80
   ```

5. 任何提案修改 1–4，必須先開新 ADR。
