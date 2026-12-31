# CI 短負載的簽章 P50 上限改為 6ms

> Lead-in：簽章 P50 的 4.4ms 上限依 P-256 的數據訂定。改用 P-384（ADR-055）後驗章較慢，正常版已逼近上限，遲早會誤擋不相關的 PR。本 ADR 依 P-384 的數據改為 6ms。

---

## Status

Accepted (2026-12-28)

- 取代：ADR-053 Status 於 2026-12-27 記錄的 signature P50 上限 4.4ms。其他類型的上限與 ADR-053 其餘決策不變。
- 裁決依據：使用者 2026-12-28 看過 11 次數據後核准 6ms。
- 同步項目：`perf/k6/plan.js`、`docs/performance.md`「CI 門檻」、`docs/adr/adr-053-ci-short-load-judged-by-medians.md`（Status 註記）、`docs/adr/adr-055-retire-p256-use-p384.md`（Trade-offs）、`docs/adr/README.md`、`tasks/todo.md`、`tasks/checkpoint.md`。

---

## Context

ADR-053 Rule 3 規定上限只能收緊，放寬要先開新 ADR 並附數據。

GitHub 上正常版的 signature P50：

| 版本 | 次數 | 最小／中位數／最大 |
|---|---|---|
| P-256 | 20 | 1.26／1.77／2.20ms |
| P-384 | 11（2026-12-28，4 種 CPU 型號） | 2.42／3.50／4.14ms |

- 11 次都通過，但最大值離 4.4ms 只剩 6%。同一型號（EPYC 7763）就從 3.50 跑到 4.14ms。
- 其他類型沒有變慢：bearer 的 P50 最大 1.19ms、P80 最大 1.39ms。
- 變慢是 ADR-055 已接受的代價，不是退步。

---

## Decision

### 1. signature 的 P50 上限改為 6ms

```js
// before
signature: ['med<4.4'],
// after
signature: ['med<6'],
```

### 2. 這是暫定值

數據只有 11 次、同一天，未達 ADR-053 Rule 3 的 20 次、跨 2 天。補足後再檢討，只能收緊。

不在範圍：bearer、invalid、scope 的上限，錯誤率與丟棄率，`cost` 的上限，以及產品標準 P99 < 50ms。

---

## Rationale

### 為什麼是 6ms，不照公式

ADR-053 Rule 3 的公式（最大值的 2 倍與最大值加 2ms，取較大者）得出 8.3ms。6ms 比最大值高 45%，已足夠避開機器差異，又較能抓到變慢。公式算出的值比較寬時沿用較嚴的值，與 ADR-053 收緊時的處理相同。

### 還擋得住什麼

先前「只有簽章慢 10ms」的故意變慢版，在 P-256 上是 11.90–12.65ms；P-384 的基準更高，同樣的退步會超過 6ms。

---

## Consequences

### Positive

- 不相關的 PR 不會因為分到較慢的機器而變紅。

### Negative / Trade-offs

- 約 2.5ms 以內（以中位數的機器計）的簽章變慢不會被短負載擋下。
  - Mitigation: `cost` 仍嚴格限制每請求的資料庫往返與記憶體配置；改到驗證路徑時依 SOP-11 重量容量。
- 上限依 11 次數據訂定，樣本較少。
  - Mitigation: Decision §2，補足 20 次後檢討。

---

## Alternatives Considered

### Alternative A: 維持 4.4ms，紅了就重跑

Rejected. 檢查會誤報就先修檢查，不靠重跑合併。

### Alternative B: 照公式改為 8.3ms

Rejected. 餘裕超出需要，較難發現變慢。

### Alternative C: 加公鑰快取，把 P50 降回來

Rejected. ADR-055 Alternative E 已裁決不做；不為了 CI 上限增加 production 的複雜度。

---

## Implementation Rules

1. `perf/k6/plan.js` 的 `gate` 對 signature 使用 `med<6`，其他上限不變。
2. 正常版滿 20 次、跨至少 2 天後檢討一次；只能收緊，放寬要另開 ADR 並附數據。
3. **驗收**：

   ```bash
   git --no-pager grep -n "signature: \['med<6'\]" -- perf/k6/plan.js
   # 預期：1 筆
   ```

4. 任何提案修改 1–3，必須先開新 ADR。
