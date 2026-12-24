---
date: 2026-12-24
type: correction
status: active
---

# 整體記憶體平穩不代表沒有大型物件（LOH）配置

**Context:** 壓力測試只看容器記憶體，曲線平穩就判定沒問題。使用者追問 LOH 後以 GC 事件追蹤，60 秒內有 4,953 次、2 GB 的 LOH 配置與 51 次由它觸發的 gen2 GC，多數來自剛為了省記憶體而改寫的稽核匯出：已分頁，但每頁仍組成 500 KB 的字串。

**Rule:** 服務的正常流程不應有 LOH 配置（單一物件 ≥ 85,000 bytes）。改寫批次、匯出或序列化後跑 `perf/run.sh allocations`；分頁要同時限制筆數與每段 bytes，並留意 `List<T>` 成長時容量加倍。只有特定條件才執行的背景工作不會出現在短時間的追蹤裡，要另外讀碼確認。

**落地:** `docs/adr/adr-038-hotpath-capacity-and-overload.md` Implementation Rule 7；`perf/run.sh allocations`（手動，不在 CI）
