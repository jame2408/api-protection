# 壓力與負載測試

目的是在上線前找出可改善之處，分數其次。在單一開發機上量到的數字只用於相對比較與找瓶頸，不能當作正式環境的容量承諾。

回答四件事：單一副本的可持續容量與瓶頸、加副本是否線性擴充、超載時如何失敗與恢復、長時間運行是否退化。
`validate-key` 的通過門檻沿用 ADR-017 Implementation Rule 6(c)：P99 < 50ms。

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
| `--profile k8s` | 預設。API 1 CPU／512 MiB（同 `deploy/k8s/base`），找單副本瓶頸 |
| `--profile host` | 受測端不限 CPU 與記憶體，量這台機器的整體上限 |
| `--replicas N` | API 副本數，前面是 nginx |
| `--repeat N` | 同一環境重複量測，每次先重啟 API、清 Redis 與 nonce。要做 A/B 比較至少 3 |
| `--diagnose` | 穩態時擷取 counters、30 秒 CPU 取樣等；診斷本身有負擔，**分數一律取自不帶此旗標的執行** |
| `--short` | 約 10 秒的縮短版，只驗證腳本可用 |

### CPU 分配

| 角色 | k8s profile（限制／cpuset） | host profile |
|:-----|:----------------------------|:-------------|
| API（每副本） | 1 CPU、512 MiB／0-3 | 不限／0-11 |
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
| `console` | 首頁、靜態資源、session、BFF 列表 | P99 < 500ms、錯誤率 ≤ 0.1% |
| `allocations` | 驗證、管理、匯出與下載同時進行，追蹤 60 秒的記憶體配置，列出每一筆 LOH 配置的型別與呼叫位置（`diag/allocations.txt`） | 本專案的程式 0 次；延遲含追蹤負擔，不計分 |
| `cost` | 低負載、背景工作關閉，量 Bearer 與簽章成功路徑每請求的 SQL 次數、實際敘述、Redis 指令、配置 bytes | 不設門檻 |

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
MIX=mixed     perf/run.sh breakpoint --repeat 3 --label base-bp-mixed           # 約 22 分
STEPS=16      perf/run.sh breakpoint --profile host --repeat 3 --label base-bp-host   # 約 26 分
export CAPACITY=<base-bp-mixed 的可持續 RPS 中位數>
perf/run.sh load,spike,overload,dependency,control-plane,console --label base-suite  # 約 28 分
perf/run.sh scale --label base-scale                                            # 約 22 分
perf/run.sh soak --label base-soak                                              # 約 33 分
DIAG_AT=290 MIX=bearer    perf/run.sh load --diagnose --label base-diag-bearer      # 約 9 分
DIAG_AT=290 MIX=signature perf/run.sh load --diagnose --label base-diag-signature   # 約 9 分
```

改一項設定或程式後，用同樣的指令、換一個 label 重跑，再 `perf/compare.sh perf/results/<基準> perf/results/<新>`。

## 結果（待量測）

| 情境 | profile／副本 | 指標 | 數值 |
|:-----|:--------------|:-----|:-----|
| cost | k8s／1 | Bearer：SQL 次數／往返／配置 bytes | 待量測 |
| cost | k8s／1 | 簽章：SQL 次數／往返／配置 bytes | 待量測 |
| lb | k8s／1 | nginx＋產生器上限 RPS | 待量測 |
| breakpoint | k8s／1 | 可持續 RPS（bearer／signature／mixed） | 待量測 |
| breakpoint | host／1 | 可持續 RPS（mixed） | 待量測 |
| scale | k8s／1、2、4 | 可持續 RPS | 待量測 |
| load | k8s／1 | 各級 P50／P95／P99 | 待量測 |
| spike | k8s／1 | 恢復時間 | 待量測 |
| overload | k8s／1 | 失敗方式、是否自行恢復 | 待量測 |
| soak | k8s／1 | 記憶體、連線、nonce／outbox／遙測積壓趨勢 | 待量測 |
| dependency | k8s／1 | 各相依停機時的錯誤率與恢復 | 待量測 |
| control-plane | k8s／1 | 管理流量與匯出對 validate-key P99 的影響 | 待量測 |
| console | k8s／1 | P99、錯誤率 | 待量測 |

## 瓶頸假設（待量測驗證）

來自讀程式碼與準備階段的低流量試跑；「預期效益」是量級判斷，以量測結果為準。試跑已直接觀察到的：#1 的逐敘述日誌、#13 的\n`DISCARD ALL`、#14 的配置量。

| # | 假設 | 位置 | 驗證方式 | 預期效益 |
|:--|:-----|:-----|:---------|:---------|
| 1 | 正式設定把每個 SQL 敘述以 Information 寫到 console（`Microsoft.EntityFrameworkCore.Database.Command`），每個驗證請求多筆多行日誌；1 CPU 下日誌格式化與 stdout 佔可觀比例 | `backend/src/Host/appsettings.json`（`Logging:LogLevel` 只壓了 `Microsoft.AspNetCore`） | `api_log.json` 的 bytes／請求；A/B：覆寫 `Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command=Warning` | 高（CPU、配置、磁碟），改一行設定 |
| 2 | 每個 Bearer 成功請求都查一次 scope 是否要求簽章，不快取 | `ValidateKeyHandler.ValidateIdentifiedKeyAsync` → `ScopeRegistryRepository.AnyRequiresSignatureAsync` | `cost` 的敘述清單 | 中高：Bearer 路徑 3 次往返少 1 次 |
| 3 | 金鑰與 policy 分兩次查詢，熱路徑沒有任何快取 | `ApiKeyRepository.GetByKeyHashAsync`、`AccessPolicyRepository.ReadByKeyIdAsync` | `cost`、`pg.json` | 中高：合併查詢或短 TTL 快取（撤銷時效是取捨） |
| 4 | 每次驗章都建 `ECDsa` 並匯入 SPKI | `SignaturePublicKey.Verify` | 簽章流量的 `hotspots-*.txt` 與配置量 | 中：依 keyId 快取公鑰物件 |
| 5 | 簽章成功每次寫一列 nonce（同步 commit 加索引維護）；清理每分鐘一次大量刪除 | `SignatureNonceStore.TryUseAsync`／`DeleteExpiredAsync` | 等待事件（WALSync）、`pg.json` 的 WAL 與 dead tuple；soak | 中：可評估批次或放寬該交易的 `synchronous_commit`（重放保護是取捨） |
| 6 | 1 CPU 限制下 .NET 用 workstation GC 且執行緒池很小，CFS 節流造成 P99 突增 | `deploy/k8s/base/api-deployment.yaml`（limits `cpu: "1"`） | counters 的 GC 與 thread pool queue；k8s 與 host profile 對照 | 中：調整 CPU limit 或副本策略 |
| 7 | 偵測引擎每輪對每個活躍金鑰逐一往返 Redis；活躍金鑰多時一輪超過 10 秒週期 | `EvaluateDetectionRulesHandler.HandleAsync`、`RedisUsageMetricsStore.GetSamplesAsync` | load／soak 時 Redis 指令量、API CPU 週期性突增 | 中高（高基數下）：pipeline 或只評估有新嘗試的金鑰 |
| 8 | 遙測每批對 Redis 每把金鑰下 5 個指令；`UsageMinuteBuckets` 依金鑰×分鐘成長 | `RedisUsageMetricsStore.AppendAsync`、`ValidationTelemetryWriter` | Redis `commandstats`、CPU、資料庫大小 | 中 |
| 9 | outbox relay 每秒最多送 100 筆且全系統單一發佈者 | `OutboxRelay.RelayPendingAsync`（`BatchSize`）、`BackgroundJobOptions.OutboxRelayInterval` | control-plane 提高 `ADMIN_RATE` 看 `outbox_pending` | 中（大量撤銷或匯入時稽核延遲） |
| 10 | 連線池預設上限 100／副本，多副本超過 `max_connections`；超載時出現 `too many clients` 而不是排隊 | `InfrastructureModule.AddInfrastructure`（`AddDbContextPool`、連線字串未設 `Maximum Pool Size`） | overload、scale 4 副本的錯誤與連線數 | 中：改善超載時的失敗方式 |
| 11 | 沒有限流或併發上限，超載時請求堆在 Kestrel 與連線池直到逾時 | `backend/src/Host/Program.cs` | overload 的結果分類與恢復時間 | 高（失敗方式）：併發上限快速回 503 |
| 12 | 稽核搜尋每次算總數，大租戶隨資料量線性變慢；匯出內容整份放在記憶體與單一欄位 | `AuditEntryRepository`、`ProcessAuditExports`、`AuditExportJob.Content` | control-plane 的管理 P99、記憶體、`pg.json` 的 seq scan | 低至中 |
| 13 | 每個查詢歸還連線後都送 `DISCARD ALL`（試跑：成功路徑 3 個查詢配 3 個 `DISCARD ALL`）；同封包不多一次往返，但資料庫多處理一倍敘述 | 連線字串與 `InfrastructureModule.AddInfrastructure`（未設 `No Reset On Close`） | `cost` 的敘述清單；A/B：連線字串加 `No Reset On Close=true`（需先確認沒有 session 層級狀態） | 低至中（PostgreSQL CPU） |
| 14 | 每個成功請求配置約 90 KB（試跑，背景工作關閉），1 CPU 下 GC 壓力與此成正比 | validate-key 整條路徑（EF 查詢、逐敘述日誌、JWT、JSON） | `cost`；依序 A/B #1、#3、#4 看下降多少 | 中高 |
| 15 | 行程剛啟動就通過 readiness，第一批請求承擔 JIT 與連線建立（試跑暖身段 P99 約 180ms） | `HealthEndpoints`、`ApiKeyManagement.Api.csproj`（未開 ReadyToRun／分層 PGO 調整） | breakpoint 的 warmup 段 | 中：影響滾動更新與擴容瞬間 |
