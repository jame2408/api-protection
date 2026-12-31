# 寫出撐得住流量的程式

這份文件整理本專案 2026-12-23 到 12-26 壓力測試中真正發生過的問題：症狀是什麼、怎麼找到、原本怎麼寫、後來怎麼改。
目的是在寫程式的當下就避開，不必等到壓力測試。

- 寫程式前的精簡規則：`.claude/references/dotnet/performance.rule.md`
- 怎麼執行量測、完整數據：[壓力與負載測試](./performance.md)
- 決策理由：[ADR-038](./adr/adr-038-hotpath-capacity-and-overload.md)、[ADR-052](./adr/adr-052-api-cpu-headroom.md)

程式範例取自專案，為了好讀而簡化；完整寫法看各節標示的類別。數字都是當時的實測，量測環境不同就不能互相比較。

## 先問這八個問題

寫完一段程式，花一分鐘對照。任何一題答不出來，就看後面對應的章節。

| 問題 | 出過的事 | 章節 |
|:--|:--|:--|
| 這個請求往返資料庫幾次？能不能一次拿齊？ | 3 次降為 1 次，是容量提升的主因之一 | 1 |
| 筆數變成一百倍時，這段會占多少記憶體？ | 匯出 3 萬筆多用 240 MB | 3 |
| 我需要的是資料，還是只要一個數字？ | 讀回全部明細只為了計數 | 2 |
| 單一字串或陣列會不會超過 85,000 bytes？ | 60 秒配置 2 GB 大型物件 | 4 |
| 這個背景工作會不會一口氣用光 CPU 或磁碟？ | 清理資料時 P99 升到 1 秒 | 5 |
| 兩個副本同時執行會怎樣？ | 90 秒內上百次死結，遺失六成以上紀錄 | 6 |
| 超過負荷時會快速失敗，還是全部卡住？ | 排隊讓 P99 變成 908ms | 7 |
| 出錯時，每個請求都會寫一筆日誌嗎？ | 停機 20 秒寫出 63 MB | 8 |

## 1. 每個請求只往返資料庫一次

**症狀**：單一副本 1,037 RPS 就到頂。

**怎麼發現**：`perf/run.sh cost` 列出每個請求實際送出的 SQL。一次驗證查了三次：金鑰、存取政策、scope 是否要簽章。

```csharp
// ❌ 三次往返；每次都要等網路，也各占一次連線
var key = await keys.GetByKeyHashAsync(hash, cancel);
var policy = await policies.EvaluateAsync(key.Id, key.TenantId, sourceIp, cancel);
var mustSign = await scopes.AnyRequiresSignatureAsync(key.Scopes, cancel);

// ✅ 一次查齊，而且查詢只編譯一次
private static readonly Func<AppDbContext, string, CancellationToken, Task<Row?>> ByHash =
    EF.CompileAsyncQuery((AppDbContext db, string hash, CancellationToken cancel) =>
        (from key in db.ApiKeys.AsNoTracking()
         where key.KeyHash == hash
         join policy in db.AccessPolicies on key.Id equals policy.KeyId into policies
         from policy in policies.DefaultIfEmpty()
         select new Row(key, policy, /* 是否要簽章 */))
        .FirstOrDefault());
```

**結果**：往返 3 → 1，每請求配置 84 KB → 46 KB。實際程式：`KeyValidationReader`。

**原則**

- 本機測試幾乎沒有網路延遲，往返的代價會被低估。正式環境每次多 0.2 到 1ms 以上。
- 唯讀查詢用 `AsNoTracking()`；每個請求都跑的查詢才值得用 `EF.CompileAsyncQuery`。
- 不要急著加快取。一次往返已經夠快，而快取會讓「撤銷立即生效」變成「過一陣子才生效」。

**同一類的陷阱：條件寫法讓索引失效。** 原本用 jsonb 的包含運算判斷 scope，資料庫只能逐列掃描；登記的 scope 越多，每個請求越慢。
改成拿 scope 名稱去查主鍵後，成本不再隨登記數成長（`JsonbFunctions.IsOneOf`）。測試資料少時看不出來，所以量測要放入夠多的無關資料。

## 2. 要數字就問數字，不要把資料搬回來算

**症狀**：1,244 RPS 時 P99 31.7ms，每 10 秒固定變慢一次。

**怎麼發現**：把背景工作逐一停用。停掉偵測引擎，P99 就變成 2.0ms。

```csharp
// ❌ 流量越大，每一輪搬回來解析的明細越多
var samples = await store.GetSamplesAsync(keyId, from, now, cancel);
var failures = samples.Count(s => !s.Success);

// ✅ 寫入時就把失敗的另外存一份，讀取時只問數量（多把金鑰合成一批送出）
var total = batch.SortedSetLengthAsync(AttemptsKey(keyId), from, now);
var failures = batch.SortedSetLengthAsync(FailuresKey(keyId), from, now);
```

**結果**：同樣流量 P99 31.7 → 2.1ms。實際程式：`RedisUsageMetricsStore.CountAsync`。

**原則**

- 看到「取回清單，再 `Count`、`Sum`、`Max`」就停下來，讓資料庫或 Redis 算。
- 只查到期的資料，不要查全部再逐筆判斷。寬限期掃描原本每分鐘載入所有輪替中的金鑰，改為條件直接寫進查詢（`GetGraceExpiredAsync`）。
- 資料只保留到用得到的長度。明細原本固定留 24 小時，現在只留到啟用中規則需要的最長時間（至少 15 分鐘）。

## 3. 記憶體用量不能跟著筆數成長

**症狀**：匯出 3 萬筆稽核時多用約 240 MB，同時驗證的 P99 升到 76ms。允許的 10 萬筆會超過容器的 512 MB 而被終止。

```csharp
// ❌ 全部載入、組成一個字串、再轉成一個 byte[]
var all = await entries.ListAsync(filter, 100_000, cancel);
job.Complete(Format(all));

// ✅ 一次 500 筆，寫完就放掉
AuditCursor? after = null;
while (true)
{
    var page = await entries.ListAsync(filter, after, PageSize, cancel);
    foreach (var entry in page)
    {
        await file.AppendAsync(Format(entry), cancel);
        after = new AuditCursor(entry.OccurredAt, entry.EventId);
    }

    if (page.Count < PageSize)
        break;

    await Task.Delay(PauseBetweenPages, cancel);
}
```

**結果**：每次匯出約 9.6 萬筆時，API 記憶體最高 174 MB，驗證 P99 3.7ms。實際程式：`ProcessAuditExportsHandler`。

**原則**

- `ToListAsync()` 前面沒有 `Take`，就要能說出最多幾筆。說不出來就分頁或用 `IAsyncEnumerable`。
- **用上一頁最後一筆的位置接續，不要用跳過 N 筆。** 跳過的筆數越多越慢，總成本隨筆數平方成長。
- 在同一個 `DbContext` 裡處理很多筆時，每批之後 `ChangeTracker.Clear()`，否則追蹤的物件會一直累積。

**串流也有陷阱：不要邊讀資料庫邊等用戶端。** 第一版把資料庫查詢直接接到下載回應，下載多久就占用連線多久；約 30 個慢速下載就能用光
連線，拖垮同一副本的驗證。改成每一段開一次短查詢，兩段之間不占用連線（`ReadFileAsync`）。

## 4. 單一物件不要超過 85,000 bytes

**為什麼**：.NET 把 85,000 bytes 以上的物件放進大型物件堆積（LOH），回收它要做最昂貴的 gen2 GC。

**症狀**：容器記憶體曲線很平穩，看起來沒問題。

**怎麼發現**：`perf/run.sh allocations` 追蹤每一筆大型配置與呼叫位置。60 秒內有 4,953 次、共 2 GB，觸發 51 次 gen2 GC。
**記憶體總量平穩，不代表沒有這個問題。**

這四種寫法都踩過：

| 寫法 | 為什麼會變大 | 改法 |
|:--|:--|:--|
| 每 500 筆組成一個字串 | 已經分頁，但一頁仍有 500 KB | 每 24,000 字元切一段（`AuditExportFile`） |
| `Encoding.UTF8.GetBytes(整段)` | 又複製一份 | 用 `StreamWriter` 邊轉邊送 |
| Redis 批次一次塞進所有指令 | 傳送緩衝跟著變大，到 512 KB | 分小批送：計數 200 把、寫入 50 筆 |
| EF 一次 `SaveChanges` 存很多筆 | 整批更新組成**一個** SQL 字串，500 筆就有 496 KB | `MaxBatchSize(50)`，一處設定全部受保護 |

```csharp
// ✅ 分頁要同時限制「筆數」和「大小」
foreach (var part in attempts.Chunk(AttemptsPerWrite))
    await WriteAsync(part, cancel);
```

**原則**

- 字串在記憶體裡每字元 2 bytes，約 42,000 字元就到門檻。
- `List<T>` 和 `StringBuilder` 成長時容量會加倍，實際配置比內容大。
- 只有特定條件才執行的背景工作不會出現在短時間的追蹤裡，要另外讀程式確認。

## 5. 背景工作要懂得讓路

背景工作和請求共用同一個行程、同一個資料庫。它跑得越快，請求越慢。

**症狀**：刪除 100 萬筆過期稽核時，驗證的 P99 最高到 1,083ms。

**怎麼發現**：量測時同步記錄資料庫在等什麼，29 條連線全都在等寫檔。

```csharp
// ❌ 有分批，但沒有停頓
while (await DeleteBatchAsync() == BatchSize) { }

// ✅ 每批之後休息；資料庫越忙，休息越久
while (true)
{
    var started = Stopwatch.GetTimestamp();
    if (await deleteBatch() < BatchSize)
        return;

    var rest = Stopwatch.GetElapsedTime(started) * 3;
    await Task.Delay(rest > MinimumRest ? rest : MinimumRest, cancel);
}
```

**結果**：和完全不清理的對照組沒有差別。實際程式：`DataRetention.DeleteInBatchesAsync`。

**原則**

- 分批解決「鎖太久」，停頓解決「搶資源」，兩個都要。
- 休息時間用倍數，不要只用固定值。只用倍數也不夠：磁碟的寫入有上限，所以另外加了至少 1 秒的下限。
- 讓路不是萬靈丹。偵測引擎也試過加停頓，各量三次看不出差別，就撤回了。

## 6. 假設永遠有兩個副本同時在跑

單一副本的測試全部通過，4 個副本才出事：約 90 秒發生 111 到 263 次死結，用量紀錄只留下 20% 到 40%。

**原因**：兩個副本同時更新同一批資料，但順序相反，互相等對方。

```csharp
// ❌ 順序由字典或分組決定，每個副本都不同
var rows = batch.GroupBy(a => a.KeyId).ToList();

// ✅ 寫入多列之前，先依主鍵排序
var rows = batch.GroupBy(a => a.KeyId).OrderBy(g => g.Key).ToList();
```

實際程式：`ValidationTelemetryWriter`。

**「先查，沒有才新增」也會出錯。** 兩邊同時查到沒有，就各新增一筆。擇一處理：

| 情況 | 做法 | 範例 |
|:--|:--|:--|
| 累加或覆寫 | 一個指令完成：`INSERT … ON CONFLICT DO UPDATE` | `CountPerMinuteAsync` |
| 只能成功一次 | 讓主鍵決定勝負：`ON CONFLICT DO NOTHING`，看影響筆數 | `SignatureNonceStore` |
| 要先讀再決定怎麼改 | 同一把交易級鎖內讀寫 | `UsageBaselineRepository.InKeyScopeAsync` |

**當機的副本不會自己放手。** 被強制終止的行程沒有關閉連線，PostgreSQL 預設約兩小時才發現，期間連線與鎖都不釋放。5 次當機就留下
52 條連線。現在每條連線都要求伺服器主動偵測，約 30 秒清掉（`InfrastructureModule` 的 `DeadPeerDetection`）。

## 7. 每一種資源都要有上限，滿了就立刻拒絕

**症狀**：4,000 RPS 時 P99 908ms，資料庫回報 `too many clients already`。

**原因**：沒有設上限，全部排隊。驅動程式預設每個副本 100 條連線，剛好等於 PostgreSQL 的預設總數，一個忙碌的副本就能擋掉所有人。

```csharp
// ✅ 連線：每個副本有上限
builder.MaxPoolSize = Math.Min(builder.MaxPoolSize, 30);

// ✅ 請求：超過能同時處理的數量，馬上回 503，不排隊
_limiter = new ConcurrencyLimiter(new() { PermitLimit = 512, QueueLimit = 0 });

// ✅ 記憶體佇列：有固定容量，並決定滿了要丟哪一筆
Channel.CreateBounded<ValidationAttempt>(new BoundedChannelOptions(capacity)
    { FullMode = BoundedChannelFullMode.DropOldest });
```

**結果**：連同第 1 節的修改，同樣流量 P99 908 → 93ms，連線固定 30 條。實際程式：`ValidationLoadShedding`、`ValidationTelemetryChannel`。

**原則**

- 呼叫端會逾時。排隊只是讓所有人一起逾時，已經逾時的請求還在占用資源。
- 檢查要放在最前面，在驗證身分和讀取內容之前。拒絕本身不能很貴。
- 丟棄的東西要計數。沒有計數，就不知道資料少了。
- 副本數 × 每副本連線數，必須小於資料庫的 `max_connections`。超過時不是變慢，而是近半數請求失敗。

## 8. 日誌量不能跟著流量成長

- **正常時**：EF 預設把每個 SQL 寫進日誌，每個請求約 18 行。關掉之後容量由 1,037 變成 2,150 RPS，只改了一行設定：
  `"Microsoft.EntityFrameworkCore.Database.Command": "Warning"`。
- **出錯時**：資料庫停機 20 秒，寫出 46.8 萬行、63 MB。

```csharp
// ❌ 每個失敗的請求記一筆
logger.LogError(ex, "Database unavailable");

// ✅ 每種錯誤每 10 秒最多一筆，並附上略過幾筆
if (outage.TryTake(now, out var unlogged))
    LogOutage(logger, ex, kind, method, path, unlogged);
```

實際程式：`UnhandledExceptionMiddleware`。

**原則**：逐請求的事情用指標計數，日誌留給需要人看的事件。

## 9. 部署設定也是效能的一部分

| 設定 | 沒設的後果 | 現在的做法 |
|:--|:--|:--|
| 自動備妥敘述 | 每次都重新規劃查詢；4 副本 5,200 RPS 就用滿資料庫 | `MaxAutoPrepare`；同樣情況到 12,207 RPS |
| 預先編譯 | 新副本剛啟動時邊編譯邊服務 | `PublishReadyToRun` |
| 動態 PGO | 啟動後幾分鐘內重新編譯，和請求搶 CPU | 關閉；啟動初期 P99 33.5 → 14.7ms |
| CPU 餘裕 | 平均 80% 看似夠用，任何瞬間飆高都會排隊 | 每副本 2 顆；容量約 3,125 → 9,537 RPS（改用 P-384 之前） |

**平均值會騙人。** CPU 平均 80% 的服務，已經沒有餘裕應付剛啟動和背景工作。

自動備妥敘述有前提：程式不可以改動連線層級的狀態（`SET`、session 級鎖），否則會影響下一個使用同一條連線的請求。`scripts/source-lint.sh` 會擋。

## 怎麼找出問題

照這個順序，多半在第二步就有答案：

1. **先看每個請求的成本。** `perf/run.sh cost`：往返幾次、配置多少。幾分鐘就看得出該改哪裡，而且不受機器影響。
2. **逐一停用，看誰消失。** 關掉日誌、背景工作、某個功能，各量一次。偵測引擎和日誌都是這樣找到的。
3. **看大家在等什麼。** CPU 沒滿卻很慢，就看資料庫等待事件與連線數；CPU 滿了才看熱點函式。
4. **追大型配置。** `perf/run.sh allocations`。
5. **加副本、加時間、弄壞相依服務。** 死結只在多副本出現；記憶體成長要長時間才看得到；超載與停機的行為要刻意製造。

### 避免得出錯誤結論

這幾次我們自己都弄錯過：

- **同時發生不等於原因。** 停頓時 CPU 都被節流，看起來是配額的錯；改成綁定一顆核心、完全沒有節流，照樣停頓。真正原因是 CPU 不夠。
  要改變一個條件再量一次，才算證明。
- **新舊版要在同一時段交錯量，至少各三次。** 同一個版本隔天的數字就會不同。差異沒有大過三次之間的落差，就當作沒有差異。
- **先懷疑量測工具。** 經 nginx 量到的 502，是 nginx 自己先撐不住；RabbitMQ 占掉的 CPU，是健康檢查造成的。
- **效能數字正常，不代表行為正確。** 這些修正上線後，獨立審查又找出 14 個問題，多數是修正本身引入的，例如裁切資料讓失敗率偏高，可能誤鎖正常的金鑰。

## 哪些有自動檢查，哪些要靠你

| 檢查 | 抓得到 | 抓不到 |
|:--|:--|:--|
| CI「每請求成本」 | 驗證路徑多一次往返、配置變多 | 其他端點、背景工作 |
| CI「短負載」 | 驗證的中位數變慢約 2ms 以上 | 小幅變慢、高流量才有的問題 |
| `SaveBatchTests` | EF 存檔產生過大的 SQL | 其他來源的大型物件 |
| `scripts/source-lint.sh` | 改動連線層級狀態 | — |

所以改到背景工作、批次、匯出或多副本共用的寫入時，**要自己跑對應的情境**，指令見 [壓力與負載測試](./performance.md)：
`allocations`（大型物件）、`maintenance`（清理）、`scale`（多副本）、`overload`（超載）。
