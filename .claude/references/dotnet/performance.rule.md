# .NET 效能規則

多數條目來自壓力測試中真正發生過的問題。原因、數據與完整範例見 `docs/performance-patterns.md`。

---

## A. 每個請求

- 熱路徑一次查齊，不逐項查詢；唯讀用 `AsNoTracking()`。驗證路徑的往返上限由 CI 檢查。
- 只要數量或極值時，讓資料庫或 Redis 算，不取回明細再 `Count`／`Sum`。
- 條件要用得到索引；以大量無關資料確認成本不隨總筆數成長。
- 不寫逐請求的日誌；用指標計數。重複的錯誤限制頻率，並附上略過的筆數。

## B. 清單、批次、匯出

```csharp
// ❌ 筆數沒有上限
var all = await query.ToListAsync(cancel);

// ✅ 以上一頁最後一筆接續（不用 Skip），每頁處理完就放掉
var page = await query.Where(x => x.Id > last).OrderBy(x => x.Id).Take(PageSize).ToListAsync(cancel);
```

- 單一字串、陣列、傳送緩衝不得達到 85,000 bytes（字串約 42,000 字元）。分頁要同時限制筆數與大小。
- Redis 批次與大量寫入用 `Chunk` 分小批；EF 每個指令的筆數已由 `MaxBatchSize` 限制，不要調高。
- 同一個 `DbContext` 處理多批時，每批後 `ChangeTracker.Clear()`。
- 串流回應不得在等待用戶端時占用資料庫連線：每段一次短查詢。

## C. 背景工作

- 分批，而且每批之後休息；休息時間取該批耗時的倍數，寫入量大時再加下限。範例：`DataRetention.DeleteInBatchesAsync`。
- 查詢條件直接篩出要處理的資料，不載入全部再判斷。

## D. 多副本

- 一次寫入多列前，依主鍵排序，否則副本之間會死結。
- 不寫「先查，沒有才新增」：用 `INSERT … ON CONFLICT`，或在同一把交易級鎖內讀寫。
- 不改動連線層級的狀態（`SET`、session 級鎖、`LISTEN`、暫存表）。

## E. 上限

- 佇列、連線、並行數都要有上限；滿了立即拒絕或丟棄，並計數。不用沒有容量的 `Channel.CreateUnbounded`。
- `Task.WhenAll` 的並行數要有上限；同一個 `DbContext` 不可並行使用。

## F. 改完之後

| 改到 | 要跑 |
|---|---|
| 驗證路徑 | 前後各三次交錯量測（ADR-038 Implementation Rule 8） |
| 批次、匯出、序列化、背景工作 | `perf/run.sh allocations` |
| 大量刪除或更新 | `perf/run.sh maintenance` |
| 多副本共用的寫入 | `perf/run.sh scale` |
