# SOP-11 容量驗證

做完會知道這個版本的金鑰驗證是否達到門檻、要部署幾個副本，以及正式環境上線後的實際延遲是否正常。

| 項目 | 內容 |
|:-----|:-----|
| 負責人 | 平台維運 |
| 何時做 | 首次上線前；改到驗證路徑、執行期套件或 .NET 版本、資料庫版本、資源限制或副本數之後；預估最高流量成長之後 |
| 需要的權限 | 一台專用測試機的 Docker；正式環境的監控查詢 |
| 預估時間 | 步驟 4 重複三次約 15 分鐘（含建置；依階段秒數推算） |

方法與判讀的完整說明見[壓力與負載測試](../performance.md)。

## 通過門檻

| 項目 | 門檻 |
|:-----|:-----|
| 延遲 | validate-key 的 P99（99% 的請求在此時間內完成）小於 50 毫秒 |
| 錯誤與丟棄 | 各不超過 0.1% |
| 單一副本容量 | 可持續上限至少 3,125 RPS（每秒請求數），正式環境按每副本 2,000 RPS 規劃。前提是 API 每副本 2 顆 CPU |

## 開始前確認

- [ ] 測試機的 Docker 分到 16 核心、8 GB 以上，磁碟剩約 5 GB。核心較少時要另設 `PERF_CPUSET_*`，且結果不能和 16 核的結果比較。
- [ ] 測試機有 `bash`、`python3`、`curl`、`openssl`。
- [ ] 測試機接上電源，沒有其他吃 CPU 的程式或容器。
- [ ] 目前的原始碼是要驗證的版本，`git status` 乾淨。
- [ ] 埠 `18880`、`18881` 沒被占用（被占用時設 `PERF_LB_PORT`、`PERF_SIGNER_PORT`）。
- [ ] 這台機器上沒有另一個人正在跑 `perf/run.sh`（共用同一組容器名稱）。

測試只在測試機上跑，**不要對正式環境跑 `perf/run.sh`**；它自建自清一套環境，資料是假的。

## 步驟

1. **確認腳本能跑。**

   ```bash
   perf/run.sh smoke --short --label <版本>-smoke
   ```

   成功：exit code 0，`perf/results/<版本>-smoke/run-1/summary.md` 的 checks 失敗數為 0。失敗先修好，不要往下。

2. **向流量提供者取得預估最高 RPS。** 由 API 業務負責人與 Gateway 團隊提供，寫進紀錄。

3. **決定副本數。** 副本數 = 最高 RPS ÷ 2,000 無條件進位，再加 1 個備援，最少 2。這是以簽章占 25% 的混合流量量得；簽章流量超過一半時改用 600（只有簽章時，實測上限為 1,250 RPS）。資料庫也要跟得上：測試中兩個副本合計 7,813 RPS 時，PostgreSQL 最高用到約 1.6 顆 CPU。

4. **量單一副本容量。**

   ```bash
   MIX=mixed START=2000 FACTOR=1.25 STEPS=5 perf/run.sh breakpoint --repeat 3 --label <版本>-bp
   ```

   階梯為 2000、2500、3125、3906、4883 RPS，某一階沒過就停。**有階沒過時 exit code 非 0 是正常的**，看結果不看 exit code。三次各看 `perf/results/<版本>-bp/run-<N>/summary.md` 的「可持續上限」。

   成功：三次的中位數至少 3,125。同時確認沒有「本次測試無效」字樣，且「重啟／OOM」各項為 `0 false`。「可持續上限：None」代表第一階就沒過。

5. **有前一版結果時比較。**

   ```bash
   perf/compare.sh perf/results/<前一版>-bp perf/results/<版本>-bp
   ```

   成功：沒有判定為退步。顯示「無法判定」代表差異在量測誤差內。

6. **檢查超載時的行為。**

   ```bash
   CAPACITY=<步驟 4 中位數，超過 6000 就填 6000> perf/run.sh overload,dependency --label <版本>-overload
   ```

   上限 6000 是因為測試用的 nginx 在約 13,000 RPS 會先撐不住（超載段是這個值的兩倍）。

   成功（看兩個情境的 `summary.md`）：超載階段回 503 而不是逾時，回落後的階段恢復正常；Redis 或 RabbitMQ 停止時驗證仍成功；PostgreSQL 停止時回 503，恢復後自動正常；沒有重啟或 OOM。

7. **確認資料庫設定。** 請資料庫管理者執行 `SHOW shared_buffers;`，成功：約為資料庫主機記憶體的四分之一。仍是預設的 `128MB` 時先調整並重啟資料庫：實測在這個值下，背景清理曾讓驗證超過門檻。

   再算連線數。30 ×（副本數 + 1）必須小於 PostgreSQL 的 `max_connections`，並留給 migration、備份與維運。`max_connections` 為 100 時最多 2 個副本。副本更多時擇一：

   - 調低每副本上限：overlay 加 `Database__MaxPoolSize: "<值>"`（至少 20）。
   - 請資料庫管理者調高 `max_connections`。
   - 改用連線池代理（注意事項見[容量與超載](../operations.md#容量與超載adr-038)）。

8. **設定副本數。** overlay 的 `kustomization.yaml` 加：

   ```yaml
   replicas:
     - name: apikeymgmt-api
       count: <步驟 3 的值>
   ```

   依 [SOP-10](sop-10-upgrade-and-rollback.md) 步驟 8 套用。成功：就緒副本數等於設定值。

9. **在正式環境確認。** 單機測試沒有真實的網路延遲與磁碟，上線後第一個流量最高的時段查監控：

   ```promql
   histogram_quantile(0.99, sum by (le) (rate(http_server_request_duration_seconds_bucket{http_route="/api/internal/v1/validate-key"}[5m])))
   sum(increase(apikeymgmt_validation_shed_total[5m]))
   ```

   成功：第一個小於 `0.05`（秒），第二個等於 `0`。

### 不通過時

依序檢查，一次只改一項，改完回步驟 4：

| 現象 | 處理 |
|:-----|:-----|
| 三次結果差很多 | 測試機有其他負載，清乾淨重量 |
| `summary.md` 中 API CPU 接近 100% | 單副本就是這個上限：加副本並照實際上限重算步驟 3；或提高 CPU limit，`ValidationLoad__MaxConcurrentRequests`（預設 512）按比例調高 |
| 新版比前一版退步 | 停止上線，把兩組 `perf/results` 交給開發團隊 |
| 資料庫等待事件多、CPU 高 | 請資料庫管理者看資料庫資源；加 API 副本不會改善 |
| 平常正常，偶爾停頓半秒以上 | 查 `shared_buffers` 是不是預設值（步驟 7） |
| 正式環境 P99 高但測試機正常 | 量 API 到 PostgreSQL、Redis 的網路往返時間與資料庫磁碟延遲 |
| `apikeymgmt_validation_shed_total` 增加 | 加副本 |

需要找瓶頸時用 `--diagnose`（見[壓力與負載測試](../performance.md)），帶此旗標的數字不可拿來判定通過。

## 驗收

- [ ] 步驟 1 checks 零失敗。
- [ ] 步驟 4 三次中位數至少 5,859 RPS。
- [ ] 步驟 6 各項符合。
- [ ] 副本數、`shared_buffers` 與連線數符合步驟 3、7。
- [ ] 正式環境流量最高時 P99 小於 50 毫秒且沒有 503 丟棄。

## 出問題時

- **停下來**：按 Ctrl-C，腳本會移除自己的容器與 volume。
- **清除殘留**：`docker compose -p apikeymgmt-perf down -v --remove-orphans`。
- **退回原狀**：步驟 7、8 改過的設定改回原值後依 SOP-10 套用。
- **找誰**：效能退步找開發團隊；資料庫上限找資料庫管理者。

## 紀錄

`perf/results/` 不進版本庫，把 `summary.md` 另外保存。

| 欄位 | 內容 |
|:-----|:-----|
| 日期、執行人 | |
| 版本（commit） | |
| 測試機核心數與記憶體 | |
| 三次可持續上限與中位數 | |
| 預估最高 RPS、副本數、`Database__MaxPoolSize` | |
| 超載與相依服務停止的結果 | |
| 正式環境 P99 | |
| 結論（通過／不通過） | |
