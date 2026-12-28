# 壓力與負載測試

目的是在上線前找出可改善之處，分數其次。在單一開發機上量到的數字只用於相對比較與找瓶頸，不能當作正式環境的容量承諾。

回答四件事：單一副本的可持續容量與瓶頸、加副本是否線性擴充、超載時如何失敗與恢復、長時間運行是否退化。
`validate-key` 的通過門檻沿用 ADR-017 Implementation Rule 6(c)：P99 < 50ms。

寫程式時怎麼避開這裡找到的問題，見[寫出撐得住流量的程式](./performance-patterns.md)。

## 需求

Docker（16 核、8 GB 以上分配給 VM；核數不同時以 `PERF_CPUSET_*` 覆寫）、bash、python3、curl、openssl。
不需要在主機安裝 k6 或 .NET。磁碟需預留約 5 GB。

## 執行

```bash
perf/run.sh <scenario[,scenario...]> [--replicas N] [--profile k8s|host] [--repeat N] [--label NAME] [--diagnose] [--short]
perf/compare.sh perf/results/<基準> perf/results/<新>
```

以逗號列出多個情境時共用同一次 seed，結果分在 `<label>/<情境>/run-N`。每次呼叫都重建環境（compose 專案 `apikeymgmt-perf`，只綁 127.0.0.1 的 18880 與 18881）、重新 seed，結束或失敗時
移除容器與 volume。`KEEP=1` 保留環境供查看；`SKIP_BUILD=1` 沿用已建好的 image（改了程式碼就不要用）。
k6 門檻未通過時 exit code 非 0，結果仍會寫出。

| 選項 | 作用 |
|:-----|:-----|
| `--profile k8s` | 預設。API 2 CPU／512 MiB（同 `deploy/k8s/base`），找單副本瓶頸 |
| `--profile host` | 受測端不限 CPU 與記憶體，量這台機器的整體上限 |
| `--replicas N` | API 副本數，前面是 nginx |
| `--repeat N` | 同一環境重複量測，每次先重啟 API、清 Redis 與 nonce。要做 A/B 比較至少 3 |
| `--diagnose` | 穩態時擷取 counters、30 秒 CPU 取樣等；診斷本身有負擔，**分數一律取自不帶此旗標的執行** |
| `--short` | 約 10 秒的縮短版，只驗證腳本可用 |

### CPU 分配

| 角色 | k8s profile（限制／cpuset） | host profile |
|:-----|:----------------------------|:-------------|
| API（每副本） | 2 CPU、512 MiB／0-3 | 不限／0-11 |
| nginx | 2 CPU／4-5 | 不限／0-11 |
| PostgreSQL | 4 CPU、1.5 GiB／6-9 | 不限／0-11 |
| Redis | 1 CPU、512 MiB／10 | 不限／0-11 |
| RabbitMQ | 1 CPU、768 MiB／11 | 不限／0-11 |
| k6、簽署器、診斷 sidecar | 12-15 | 12-15 |

背景工作照正式設定開啟（`cost` 除外）。與正式部署的差異：`RequireSignatureByDefault=false`（混合流量需要
Bearer）、JWT 用對稱金鑰（非 OIDC）、nginx 代替 Kubernetes Service、`SignatureValidation:AllowedAuthorities` 設一個值。
`max_connections` 用 PostgreSQL 預設的 100（`PERF_PG_MAX_CONNECTIONS` 可改）。

## 資料

`perf/tool`（用系統自己的 domain 與 hasher 產生，以 binary COPY 寫入，不產生 outbox 事件）：10 萬把金鑰
（Bearer 與 Signature 各半，10% 撤銷、5% 到期，20% 帶 IP 白名單）、1,000 租戶、20,000 consumer、100 萬筆稽核
（前 10 個租戶各 3%）、一條只通知且打不到門檻的偵測規則、20 筆告警。數量可用 `PERF_KEYS`、`PERF_TENANTS`、
`PERF_AUDIT` 調整。

簽章請求由獨立的簽署器（沿用 `samples/request-signing` 的 profile 實作）在 k6 取用時分批簽，每個 nonce 只用一次。
任何 `SIGNATURE_INVALID` 或 `SIGNATURE_REPLAYED` 會讓整次測試中止並標示無效。

## 情境

全部用 open model 的 arrival rate，回應變慢不會降低送出速率（避免 coordinated omission）。回 200 但 `valid` 或
`errorCode` 不如預期也算失敗。`CAPACITY` 是 `breakpoint` 量到的單副本上限（預設 400），多數情境的速率由它推導。

| 名稱 | 內容 | 通過門檻 |
|:-----|:-----|:---------|
| `smoke` | 每個端點各一次並檢查內容 | checks 100% |
| `load` | 25%／50%／75% 各 2 分。混合流量：Bearer 60%、簽章 25%、無效金鑰 10%、scope 不足 5%，20% 流量集中在 100 把熱門金鑰 | P99 < 50ms、錯誤率 ≤ 0.1%、丟棄 ≤ 0.1% |
| `breakpoint` | 每階 30 秒、每階 ×1.3（`START`、`FACTOR`、`STEPS`），超過門檻即停。`MIX=bearer`、`signature`、`mixed` 各跑一次 | 同上；可持續上限＝最後一個連續通過的階段 |
| `lb` | 同 breakpoint，打 nginx 的靜態回應，量 nginx 加產生器本身的上限 | 同上 |
| `spike` | 穩態 → 5 倍 30 秒 → 回落，每 10 秒一段看恢復時間 | 穩態與恢復段套門檻 |
| `overload` | 上限 2 倍 1 分鐘後回落 | 恢復段套門檻；超載段只記錄失敗方式 |
| `soak` | 上限 50%、30 分鐘，分 6 段 | 各段套門檻；另看記憶體、連線、積壓是否成長 |
| `scale` | 1／2／4 副本各跑 breakpoint（`START` 依副本數放大） | 比較可持續上限 |
| `dependency` | 穩態下依序停 Redis、RabbitMQ、PostgreSQL 各 20 秒 | PostgreSQL 停機段之外套門檻 |
| `control-plane` | 單純驗證 → 加管理 API（列表、搜尋、詳情、建立後撤銷、稽核查詢）→ 再加匯出 | validate-key P99 < 50ms；管理 API P99 < 1s |
| `maintenance` | 上限 50%，同時刪除 100 萬筆到期稽核並執行金鑰到期、閒置掃描；每 10 秒一段（`maintenance.txt` 列出清理進度，`waits.txt` 列出資料庫在等什麼） | 各段套門檻 |
| `console` | 首頁、靜態資源、session、BFF 列表 | P99 < 500ms、錯誤率 ≤ 0.1% |
| `allocations` | 驗證、管理、匯出與下載同時進行，追蹤 60 秒的記憶體配置，列出每一筆 LOH 配置的型別與呼叫位置（`diag/allocations.txt`） | 本專案的程式 0 次；延遲含追蹤負擔，不計分 |
| `cost` | 低負載、背景工作關閉，量 Bearer 與簽章成功路徑每請求的 SQL 次數、實際敘述、Redis 指令、配置 bytes | `perf/lib/perf.py` 的 `COST_LIMITS` |
| `gate` | 300 RPS 混合流量 30 秒，CI 用；只抓明顯變慢或壞掉，不量容量 | 各類型的 P50、bearer 的 P80、錯誤率 ≤ 0.1%、丟棄 ≤ 1%（`docs/adr/adr-053-ci-short-load-judged-by-medians.md`） |

## 輸出與判讀

`perf/results/<label>/run-N/`（不入版控）：

| 檔案 | 內容 |
|:-----|:-----|
| `summary.md`／`summary.json` | 一頁摘要與機器可讀版本 |
| `k6.json`、`k6.log` | k6 原始指標與輸出 |
| `env.json` | 主機、容器限制、映像 ID、commit、是否有未提交變更 |
| `observe.jsonl` | 每 5 秒（診斷時 1 秒）：docker stats、重啟與 OOM、連線與等待事件、鎖、outbox、nonce、Redis 記憶體、佇列 |
| `pg.json` | `pg_stat_statements` 前 20、seq／index scan、未使用索引、WAL、autovacuum、temp、deadlock |
| `api_log.json` | API 日誌行數、bytes、error 數 |
| `diag/`（`--diagnose`） | `counters-N.json`（runtime、Kestrel、Npgsql、簽章拒絕）、`trace.nettrace`、`hotspots-exclusive.txt`、`hotspots-inclusive.txt`。取樣涵蓋所有執行緒（牆鐘時間），已濾掉常見等待框架；百分比不是 CPU 佔比，細看用 `dotnet-trace convert` 轉成 speedscope |

判讀順序：

1. 先確認測試有效：沒有 `signature_broken`；k6 容器 CPU 明顯低於 400%（產生器未飽和）；`lb` 的上限遠高於受測值。
2. 有丟棄的 iteration 代表送不到目標速率，該階段的延遲不可當作該速率下的數字。
3. API CPU 貼著限制是 CPU 瓶頸，看 `hotspots-*.txt`；CPU 有餘裕但延遲高，看等待事件、連線數、執行緒池佇列。
4. 先看 `cost`：每請求的往返與配置通常直接指出可改善處。
5. `compare.sh` 取中位數，差異不大於兩組離散程度（max−min）就標「無法判定」，不要據此下結論。

遙測丟棄沒有計數器（`ValidationTelemetryChannel` 滿了直接丟最舊的），摘要以
`UsageMinuteBuckets` 的合計對照 k6 送出的可歸屬請求數推算。

## 限制

- 單機：受測端、相依服務、產生器共用同一顆 CPU、記憶體匯流排與磁碟；cpuset 只隔開排程。
- Docker Desktop 的虛擬化與虛擬磁碟：fsync 成本與正式環境不同，寫入密集路徑（nonce）尤其如此。
- 網路是同一 bridge／loopback，沒有實際的往返延遲；正式環境每次往返多 0.2–1ms 以上，往返次數的影響會被低估。
- 單次 30 秒階段不足以反映 JIT 分層與 autovacuum 的長期行為，以 `soak` 補足。

## 正式量測順序

先接上電源、關閉其他吃 CPU 的程式。時間含每次呼叫約 2 分鐘的建置與 seed，合計約 3.5 小時。

```bash
perf/run.sh cost --repeat 3 --label base-cost                                   # 約 12 分
perf/run.sh lb --label base-lb                                                  # 約 7 分
MIX=bearer    perf/run.sh breakpoint --repeat 3 --label base-bp-bearer          # 約 22 分
MIX=signature perf/run.sh breakpoint --repeat 3 --label base-bp-signature       # 約 22 分
MIX=mixed START=1000 FACTOR=1.25 STEPS=8 perf/run.sh breakpoint --repeat 3 --label base-bp-mixed   # 1,000 到 4,768 RPS
STEPS=16      perf/run.sh breakpoint --profile host --repeat 3 --label base-bp-host   # 約 26 分
export CAPACITY=<base-bp-mixed 的可持續 RPS 中位數>
perf/run.sh load,spike,overload,dependency,control-plane,console --label base-suite  # 約 28 分
perf/run.sh scale --label base-scale                                            # 約 22 分
perf/run.sh soak --label base-soak                                              # 約 33 分
DIAG_AT=290 MIX=bearer    perf/run.sh load --diagnose --label base-diag-bearer      # 約 9 分
DIAG_AT=290 MIX=signature perf/run.sh load --diagnose --label base-diag-signature   # 約 9 分
```

breakpoint 不指定階梯時從 100 RPS 起跳、最高約 1,800，量不到混合流量的上限；下面結果用的是上列的階梯。階梯不同的結果
不能互相比較，前段流量也是暖機。

改一項設定或程式後，用同樣的指令、換一個 label 重跑，再 `perf/compare.sh perf/results/<基準> perf/results/<新>`。

## CI 門檻

`.github/workflows/perf.yml` 在後端程式、套件、.NET 版本或 `perf/` 有改動時執行 `cost` 與 `gate`（`docs/adr/adr-050-performance-gate-in-ci.md`）。容量不在 CI 量：共用機器的雜訊太大。

每請求成本的上限：Bearer 1 次資料庫往返、52,000 bytes；簽章 2 次、73,000 bytes；兩者都不得有 Redis 指令。要放寬時先做
A/B，再改 `COST_LIMITS`，並在 commit 寫明原因。

2026-12-26 在本機限制 4 核、5,000 把金鑰下驗證，測試約 2 分鐘（不含建置映像）：

| 版本 | 結果 | Bearer 往返／配置 | P99 |
|:-----|:-----|:------------------|:----|
| 正常版，5 次 | 都通過 | 1／46,964–47,007 bytes | 3.3–3.8ms |
| 多一次資料庫往返 | 擋下 | 2／55,109 bytes | 3.8ms |
| 每請求多配置 16 KB | 擋下 | 1／63,479 bytes | 3.4ms |
| 每請求多 60ms | 擋下 | 取樣時間不夠，量測作廢 | 64ms |

前兩種退步從延遲看不出來，所以兩種門檻都要有。

GitHub 上的正常版（同日）：`cost` 4 次，Bearer 配置 46,950–47,012 bytes；`gate` 在 5 台機器共 13 次，P99 2.8–19.6ms，全部通過。
暖機要 30 秒：第一次只暖機 15 秒，P99 是 72ms。工作時間（含建置）`cost` 約 2 分 35 秒、`gate` 約 3 分 20 秒。

`gate` 現在看各類型的中位數（`docs/adr/adr-053-ci-short-load-judged-by-medians.md`）。上限依正常版 20 次（2026-12-26 十二次、12-27 八次，6 種 CPU 型號）訂定：

| 項目 | 正常版，最小／中位數／最大 | 上限 | 故意變慢版 |
|:-----|:---------------------------|:-----|:-----------|
| bearer P50 | 0.73／1.01／1.19ms | 3ms | 每個請求慢 5ms：5.99–6.38ms |
| invalid P50 | 0.62／0.86／1.04ms | 3ms | 同上：5.86–6.17ms |
| scope P50 | 0.72／1.01／1.17ms | 3ms | 同上：5.99–6.40ms |
| signature P50 | P-384：2.42／3.50／4.14ms | 6ms | 只有簽章慢 10ms，P-256：11.90–12.65ms |
| bearer P80 | 0.78／1.10／1.43ms | 3.5ms | 三成請求慢 20ms：21.01–21.66ms |

20 次正常版都通過，9 次變慢版都擋下。signature 一列是改用 P-384 後的 11 次（2026-12-28，4 種 CPU 型號），上限暫定，補足 20 次後檢討（`docs/adr/adr-056-ci-signature-p50-limit-for-p384.md`）；改用前的 20 次為 1.26／1.77／2.20ms。以下只列出、不擋：

- signature 的 P80（P-256）：19 次在 1.39–2.62ms，一次遇到停頓的機器是 49.9ms。設了就會誤報。
- 每請求 CPU：0.96–1.54ms，隨 CPU 型號差到 1.6 倍，分不出是程式還是機器。

## 結果（2026-12-24）

單一開發機：Apple Silicon 16 核、Docker Desktop、PostgreSQL 17、.NET 10。除另註明外，API 每副本 1 CPU／512 MiB；2026-12-26 起改為 2 CPU，見「[API 改為 2 顆 CPU 之後](#api-改為-2-顆-cpu-之後2026-12-26adr-052)」。
「改善前」是 `b0051a7`，「改善後」除註明外是 `cbe9da9`（scope registry 另有 3,000 筆無關登記）。重複三次者列中位數。

### 容量（可持續 RPS：P99 < 50ms、錯誤與丟棄 ≤ 0.1%）

| 項目 | 改善前 | 改善後 | 備註 |
|:-----|:-------|:-------|:-----|
| Bearer | 1,037（500–1,037） | 4,578（三次相同） | |
| 簽章 | 816（816–1,060） | 1,953（三次相同） | 前後階梯不同，倍數為約略值 |
| 混合流量 | 未量 | 3,815（3,052–3,815） | 建議以每副本 2,000 RPS 規劃 |
| 混合流量，2 副本 | 未量 | 5,070 | 單次；`0afc68b` 為 6,591 |
| 混合流量，4 副本 | 未量 | ≥ 12,500（階梯頂端，三次相同） | 資料庫 CPU 最高 222% |
| 混合流量，不限 CPU 與記憶體 | ≥ 5,119（階梯頂端） | 15,059（10,756–15,059） | 整台電腦的上限，量於 `0afc68b` |
| nginx＋產生器 | 15,188 | 同左 | 不限資源與多副本的數字已接近它，實際上限可能更高 |

三次結果相同代表都停在同一階，不代表誤差為零；相鄰兩階差 1.25 倍。

### 每請求成本

| 路徑 | 資料庫往返 | `DISCARD ALL` | 配置 |
|:-----|:-----------|:--------------|:-----|
| Bearer | 3 → 1 | 3 → 0 | 84 KB → 43 KB |
| 簽章 | 3 → 2 | 3 → 0 | 89 KB → 61 KB |

### 情境（改善後，混合流量，容量基準 3,815）

| 情境 | 結果 |
|:-----|:-----|
| load | 2,861 RPS：P99 24.7ms，零錯誤 |
| spike | 1,144 → 5,722 RPS：27% 回 503，P99 267ms；回落後第一個 10 秒零錯誤 |
| overload | 7,630 RPS：51% 回 503，P99 291ms，無逾時或重啟；回落後第一個 10 秒零錯誤、P99 43ms |
| dependency | Redis、RabbitMQ 停機零錯誤（RabbitMQ 停機瞬間約 50ms 停頓，0.24% 未送出，略高於丟棄門檻）；PostgreSQL 停機回 503，恢復後自動正常，20 秒停機的日誌 0.2 MB |
| control-plane | 管理流量與匯出並行：validate-key P99 4.1ms |
| control-plane，每次匯出約 9.6 萬筆 | validate-key P99 3.7ms，API 記憶體最高 174 MB（量於 `0afc68b`） |
| console | P99 9.5ms |
| soak | 2 副本、1,500 RPS、30 分鐘：各段 P99 1.7–2.0ms，零錯誤、零死結；記憶體與積壓不成長 |
| allocations | 本專案與套件皆 0 次 LOH 配置 |

改善前以 4,000 RPS 超載（已關 SQL 日誌）時 P99 908ms、連線用光；改善後同流量未達上限，P99 93ms。

### 找到並修正的問題

| 問題 | 證據 | 修正 |
|:-----|:-----|:-----|
| 每個 SQL 寫進日誌 | 每請求約 18 行；關閉後容量 1,037 → 2,150 RPS | 日誌等級 |
| 偵測引擎讀回全部明細 | 停用後 1,244 RPS 的 P99 31.7 → 2.0ms | Redis 只回次數 |
| 三次資料庫往返 | `cost` | 合併為一個預先編譯的查詢 |
| 每次重新規劃查詢 | 4 副本 5,200 RPS 用滿 4 核的資料庫 | 自動備妥敘述 |
| 單一副本用光資料庫連線 | 超載時 `too many clients already` | 每副本上限 30 |
| 超載時全部排隊 | P99 908ms | 併發上限，立即回 503 |
| 多副本寫入死結、遙測遺失 | 4 副本 111–263 次，用量只留下 20–40% | 固定寫入順序 |
| 稽核匯出整份放記憶體 | 3 萬筆多用約 240 MB | 分頁處理、串流下載 |
| 背景工作配置大型物件 | 60 秒 4,953 次、2 GB，51 次 gen2 | 串流與小段 |
| 資料庫停機時日誌暴增 | 20 秒 63 MB | 每副本每 10 秒一筆 |
| Redis 明細固定保留 24 小時 | 每筆約 210 bytes | 依規則窗口保留 |
| 剛啟動時的 JIT 停頓 | 20 秒後接 1,908 RPS 的 P99 70.8 → 8.5ms | ReadyToRun、關閉動態 PGO |
| `UsageBaselines` 並行重複建立 | smoke 的 `23505` | 每把金鑰的交易級鎖 |

叢集實測另發現：強制刪除的 Pod 會在 PostgreSQL 留下連線（與鎖）約兩小時，改由連線設定要求伺服器偵測。
量測之後的獨立審查另找出 14 項，多數是上述修正引入的（失敗率因裁切偏高、下載占用連線、匯出缺段、逐列掃描 scope 等），
皆已修正；效能數字正常不代表行為正確。

### 驗證時多讀租戶狀態與平台設定之後（ADR-039）

相同階梯各量三次。往返次數（1／2）與 LOH（0）不變，每請求配置多不到 1 KB。

| 混合流量 | 之前 | 之後 |
|:-----|:-----|:-----|
| 可持續 RPS（中位數） | 3,815 | 3,815 |
| 1,953 RPS 的 P99 | 4.5ms | 3.1ms |
| 2,441 RPS 的 P99 | 7.1ms | 7.0ms |
| 3,052 RPS 的 P99 | 5.9ms | 27.7ms |

3,052 RPS 的退步三次都出現，仍在 50ms 門檻內：單顆 CPU 的餘裕變少，瞬間用完配額的次數增加。每副本 2,000 RPS 的規劃值不變。

### 加上安全告警與指標匯出之後（ADR-040）

相同階梯。前兩欄在同一時段交錯各量四次，第三欄是開啟 OTLP 匯出（每 10 秒推送）的三次；數字為 P99 的最小到最大值。

| 混合流量 | 之前 | 之後 | 之後，開啟指標匯出 |
|:-----|:-----|:-----|:-----|
| 2,441 RPS | 3.9–32ms | 4.2–28ms | 3.9–17ms |
| 3,052 RPS | 7.8–33ms | 6.2–34ms | 14–28ms |
| 3,815 RPS | 26–94ms | 39–74ms | 81–126ms |

3,052 RPS 每次都通過 50ms 門檻，看不出差異。3,815 RPS 是這台機器的容量邊緣，前後兩版都時過時不過，先前記錄的
「可持續 3,815」應視為 3,052 到 3,815 之間；開啟匯出後三次都沒通過，代表邊緣再低一些。每副本 2,000 RPS 的規劃值不變。

告警查詢的最壞情況（窗口 24 小時、432 萬列、50 萬個來源）成立不到 2 秒、重算不到 0.6 秒，每 30 秒一次，只在一個副本執行。

### 規範符合性改善之後（2026-12-25，ADR-044 至 047）

基準是 `cf37f0b`，與新版在同一時段交錯量測。**單副本與多副本都看不出變慢**；每請求的資料庫往返（1／2）不變，配置多約 2 KB。
當天兩個版本的絕對數字都比 12-24 低，跨日的數字不能直接比較。

| 項目 | 之前 | 之後 |
|:-----|:-----|:-----|
| 混合流量，可持續 RPS（各 3 輪） | 3,052（一輪在 1,953 就中止） | 3,052（3 輪都過） |
| Bearer，可持續 RPS（各 2 輪） | 3,663（一輪在 2,930 就中止） | 3,663（2 輪都過） |
| 簽章，1,953 RPS（各 6 輪） | 過 3 輪 | 過 4 輪 |
| 混合流量，4 副本，8,000 RPS（各 3 輪） | 全過，P99 11–12ms | 全過，P99 9–14ms |
| 混合流量，4 副本，11,313 RPS（各 3 輪） | 過 1 輪 | 過 2 輪 |

| 情境（新版） | 結果 |
|:-----|:-----|
| load | 2,861 RPS：P99 36ms，零錯誤 |
| spike、overload | 超出的 38%、57% 回 503；回落後第一個 10 秒 P99 低於 50ms，錯誤率 0.04% 以下 |
| dependency | Redis、RabbitMQ 停機零錯誤；PostgreSQL 恢復後自動正常 |
| control-plane | 管理流量與匯出並行：validate-key P99 4.0ms |
| console | P99 10ms，零錯誤 |
| soak | 2 副本、1,500 RPS、30 分鐘：各段 P99 1.8–2.2ms，零錯誤；記憶體在 143–155 MiB 趨平 |
| allocations | 0 次 LOH 配置 |
| maintenance（`shared_buffers=384MB`，3 輪） | 每輪清理 100 萬筆稽核，前兩輪另通知共 1.7 萬把金鑰：72 個 10 秒區段全過，最差 P99 46ms。沒有清理的對照組（128 MB，3 輪）71 段過，最差 51ms |

這一輪找到並修正的問題：

| 問題 | 證據 | 修正 |
|:-----|:-----|:-----|
| 清理稽核時驗證變慢 | P99 最高 1,083ms；資料庫 29 條連線都在等 `IO:DataFileWrite` | 每批之間至少休息 1 秒，約每秒 5,000 筆 |
| 偵測引擎的查詢緩衝進入 LOH | 一次 256 KB 的 `byte[]` | 每 200 把金鑰一批 |
| 量測工具把錯誤數一律算成 0 | 日誌改為 JSON 後比對不到 | 兩種格式都認 |
| `console` 情境 29% 錯誤 | 全部流量共用一個登入，被管理 API 限速擋下 | 分散到 30 個登入 |

量測時要注意：

- **副本數乘以 30 超過 `max_connections` 時不是變慢，而是近半數請求失敗。** 4 副本配預設的 100：兩個版本的錯誤率都在
  23–45%、P99 2 秒以上；調到 200 之後恢復正常。量 3 個以上副本時設 `PERF_PG_MAX_CONNECTIONS=200`。
- 剛啟動就打滿會量到冷啟動。先用約一半的流量暖機再加壓。
- 清理的結果受 PostgreSQL 的 `shared_buffers` 影響：預設 128 MB 時 96 段有 1 段沒過
  （P99 734ms，30 條連線都在等寫檔），384 MB（記憶體的四分之一）時 72 段全過。各只有 3 到 4 輪，方向清楚，但不是精確的界線。

### 套件與 .NET 升版之後（2026-12-26）

`007971c` 與 `d0263e6`（Wave 32 收尾修正，加上 EF Core、Npgsql、MassTransit 與 .NET SDK 升版）在同一時段交錯各三次，混合流量。
**看不出變慢。**

| 項目 | 之前 | 之後 |
|:-----|:-----|:-----|
| 可持續 RPS | 3,125（一次 2,500） | 3,125（一次 2,500） |
| 2,000 RPS 的 P99 | 3.8–13.2ms | 4.6–7.1ms |
| 2,500 RPS 的 P99 | 4.3–25.8ms | 4.8–5.4ms |
| 3,125 RPS 的 P99 | 22.8–59.8ms | 26.2–42.9ms |
| API 平均 CPU | 58–60% | 59–62% |
| 每請求配置，Bearer／簽章（各一次） | 45.3／62.9 KB | 46.3／63.9 KB |

資料庫往返不變（1／2）。`compare.sh` 把 CPU 標為退步（中位數多 3 個百分點），但兩組範圍重疊。3,125 RPS 是邊緣，時過時不過的
原因見下一節；每副本 2,000 RPS 的規劃值不變。

| 情境（之後，容量基準 3,125） | 結果 |
|:-----|:-----|
| load | 2,344 RPS：P99 4.9ms，零錯誤 |
| overload | 6,250 RPS：45% 回 503，P99 304ms，無重啟；回落後第一個 10 秒 P99 33ms，零錯誤 |
| dependency | Redis、RabbitMQ 停機零錯誤，但 RabbitMQ 停機段有 0.32% 未送出，略高於 0.1% 門檻（12-24 為 0.24%）；PostgreSQL 恢復後自動正常 |
| allocations | 0 次 LOH 配置 |

### API 改為 2 顆 CPU 之後（2026-12-26，ADR-052）

1 顆 CPU 在 3,125 RPS 平均已用約 80%，剛啟動與每 10 秒一次的偵測引擎會讓它用滿，請求排隊，所以時過時不過。
當時以每副本 5,000 RPS 規劃；改用 P-384 後的現值見「[請求簽章改用 P-384 之後](#請求簽章改用-p-384-之後2026-12-27adr-055)」。

| 混合流量 | 1 顆 CPU | 2 顆 CPU |
|:-----|:-----|:-----|
| 可持續 RPS | 約 3,125，時過時不過 | 9,537（6 次相同），P99 27–39ms |
| 3,125 RPS 的 P99 | 每輪都有沒過的段，最差 205ms | 1.7–2.4ms |
| 兩個副本，可持續 RPS | 未量 | ≥ 12,500（階梯頂端，3 次），10,000 RPS 的 P99 10–14ms |
| 每請求往返，Bearer／簽章 | 1／2 | 1／2 |

| 情境（2 顆 CPU，單一副本） | 結果 |
|:-----|:-----|
| load | 5,722 RPS：P99 5.4ms，零錯誤 |
| overload，直連 API（2 次） | 13,000 RPS：約 6% 回 503，P99 83–84ms；回落後第一個 10 秒 P99 4ms 以下，零錯誤 |
| dependency | Redis、RabbitMQ 停機零錯誤、零丟棄；PostgreSQL 恢復後自動正常 |
| control-plane | 管理流量與匯出並行：validate-key P99 2.9ms |
| soak | 4,000 RPS、10 分鐘：各段 P99 2.7–3.4ms，零錯誤；記憶體 138–168 MiB，不成長 |
| allocations | 修正下列兩處後 0 次 LOH 配置（3 次） |

| 問題 | 證據 | 修正 |
|:-----|:-----|:-----|
| 告警多時一次存檔的 SQL 進入 LOH | 500 筆存檔最大 496 KB | 每個指令最多 50 筆 |
| 用量一次寫入 Redis 的緩衝進入 LOH | 3,052 RPS 時約每分鐘一筆 512 KB | 每 50 筆寫一次 |

量測時要注意：

- **nginx 只分到 2 顆 CPU，13,000 RPS 的超載會先把它用滿**，出現 502／504，回落段也失敗；直連 API 則正常。看到 502／504 先查 `lb` 的 CPU。
- 單一副本 9,537 RPS 時 PostgreSQL 已用將近 2 顆 CPU，容量不能直接乘以副本數。

### 請求簽章改用 P-384 之後（2026-12-27，ADR-055）

**以每副本 2,000 RPS 規劃**，取代先前的 5,000。舊版是 `def027c`，與新版交錯量測；每副本 2 顆 CPU。

| 項目 | P-256 | P-384 |
|:-----|:-----|:-----|
| 載入公鑰加驗章，正式映像內 | 約 129 µs | 約 1,000 µs（載入公鑰約 600 µs） |
| 300 RPS 時簽章 P50／P99（3 次） | 1.61–1.66ms／3.6–3.7ms | 2.44–2.47ms／4.2–4.3ms |
| 混合流量，可持續 RPS | ≥ 7,451（階梯頂端，3 次） | 3,906（3 次相同），P99 12–20ms |
| 混合流量，兩個副本 | 未重量 | 7,813（6,250–7,813，3 次） |
| 只有簽章，可持續 RPS | 4,768（3 次相同） | 1,250（1 次） |
| 每請求往返，Bearer／簽章 | 1／2 | 1／2 |
| 簽章每請求配置 | 63,802 bytes | 64,184 bytes |

簽章用的 P-384 金鑰載入一把約 1ms：壓測工具原本在第一次使用時才載入，會先於 API 滿載。現在啟動時全部載入，並分到 4 顆 CPU。

### 已知限制

- **冷啟動**：1 顆 CPU 時，啟動後最初 20 秒內接近 2,000 RPS 的 P99 約 60–110ms；2 顆時在 3,125 RPS 為 2.2ms。
- **簽章容量**遠低於 Bearer。每次驗章重新載入公鑰約 600 µs，未快取（理由見 ADR-055 Alternative E）。
- **`GEO_DISTANCE` 規則**仍讀明細，成本與流量成正比，未在負載下量測。
- **稽核搜尋**每次計算總數，9.6 萬筆約 43ms，隨租戶資料量線性成長。
- 每小時的基線計算、寬限期掃描未在 `allocations` 的流量中觸發，只有功能測試。

### 上線前仍須在目標環境驗證

- 實際網路延遲、儲存設備的 fsync、CPU 型號與節流行為下的容量。
- Gateway 對 503、逾時的處理，以及邊緣快取命中率。
- 副本數 × 每副本連線數與資料庫 `max_connections` 的配置。
