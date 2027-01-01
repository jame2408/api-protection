# Checkpoint

> 唯一續接入口（`docs/adr/adr-013-content-tiering-and-injection-slimming.md` 決策 (c)）。欄位比照 `tasks/_templates/checkpoint.md`；歷史交接紀錄見 git log。新 session 直接讀本檔即可接手。

---

## 分支

小改動直接推 `main`，較大或高風險的變更開 PR（`docs/orchestration.md` §7）。

## 已完成（含 commit hash）

> **2026-12-22～23：產品開發完成（後端、管理介面、單一登入、團隊存取、請求簽章、Kubernetes 部署）**。使用者以 /goal 指示「完成本專案開發，功能或需求問題依最佳實務自行處理，過程都自己決策」，據此 backlog 晉升與規格缺口裁決委派給協調者。範圍 `cbe1a91..HEAD`；`.feature` 260/260、無 `@ignore`。

- **Wave 8–21**（2026-12-22～23，ADR-031～037）：後端六個 BC、管理介面、團隊存取、OIDC、請求簽章、Kubernetes 部署，與四輪獨立審查。細節見 git log 與各 ADR。
- **Wave 22**（2026-12-24，ADR-038）：壓力與負載測試（`perf/`、`docs/performance.md`）並修正 13 項問題，第五輪獨立審查另修 14 項。單一副本（1 CPU）Bearer 可持續 1,037 → 4,578 RPS、簽章 816 → 1,953；超載快速回 503；另修正多副本遙測死結、稽核匯出耗盡記憶體、LOH 配置、停機日誌暴增。叢集實測另修正當機副本的連線與鎖約兩小時不釋放（`cf69061`）。含 migration `StoreAuditExportsInChunks`。
- **Wave 24**（2026-12-24，ADR-039）：對自建環境實際攻擊後修正。輪替沿用 policy、寬限期上限 7 天、暫停租戶即停用金鑰、收回 scope 即停用；平台設定頁與安全事件頁（登入異常、錯誤金鑰、跨租戶嘗試，只記錄不告警）；管理操作補稽核；拒絕公開的開發用機密；管理介面移除可耗盡記憶體的圖示端點、下載流量控制、HSTS。CI 固定 action 版本，新增每週弱點掃描。第六輪獨立審查另修 13 項。含 migration `AddPlatformSettingsAndSuspension`、`AddSecurityEvents`。
- **Wave 25**（2026-12-24，ADR-040）：安全事件告警（四種規則、門檻與冷卻可調、合併通知、確認與結案，介面 `/security-alerts`）；以 OTLP 匯出指標與 Prometheus 規則範例（`deploy/monitoring/`）；資安層級的暫停只有資安層級能解除。第七輪獨立審查與實機攻擊另修 10 項，含「填滿告警名額後新來源不再通知」與 webhook 沒有 `Content-Length`。含 migration `AddSecurityEventAlerts`、`AddKeySuspensionLevel`。
- **Wave 26**（2026-12-24）：備份與還原腳本、演練（`deploy/backup/`，`.github/workflows/restore-drill.yml` 每週執行）與手冊；暫停輪替中的金鑰時可一併暫停另一把（`includeRotationPair`），介面要求明確選擇。演練證實還原後「備份之後才撤銷的金鑰」會復活，手冊已寫明補做步驟。
- **Wave 27**（2026-12-24，ADR-041）：`System` 拆成 `KeyValidator`、`LeakReporter`、`KeyLocker`，舊角色過渡期可用、可由設定關閉並看得出誰還在用；13 份 SOP 與上線檢查表（`docs/sop/`），指令以本機 compose、真瀏覽器與 kind 叢集實測。叢集實測另修正：當機瞬間正在收資料的連線約 16 分鐘才釋放，改為約 30 秒（`tcp_user_timeout`）。
- **Wave 28**（2026-12-24，ADR-042）：管理 API 限速（每個登入者每分鐘 300、較重操作 30、未登入來源 60；平台設定可調、各副本各自計數），系統帳號端點不限。API 金鑰的限流仍由 Gateway 執行。含 migration `AddManagementRateLimits`。
- **Wave 29**（2026-12-25，ADR-043）：登出使權杖立即失效（API 端作廢名單，只存雜湊；人員的每個管理請求查一次、不快取，validate-key 不查）；每個租戶待核可的 scope 最多 50 個。獨立審查另修正：前端曾把任何 401 當成已作廢、還原手冊的等待步驟照做無效。含 migration `AddRevokedTokens`。
- **Wave 32**（2026-12-25，ADR-044～047）：逐條對照 RFC、NIST、ASVS、台灣防護基準、個資法等（`docs/standards/`）並補上缺口。強制登出、已登出權杖告警、金鑰到期與閒置通知、效期上限；權杖與登入檢查收緊；稽核保存 3 年並由資料庫函式到期刪除；pepper 可更換（`deploy/k8s/rotate-pepper.sh`）、金鑰 160 bits（**舊金鑰全部失效**）、API 內建 HTTPS；outbox 告警、JSON 日誌、鎖定檔、SBOM。負載測試新舊版交錯，看不出變慢；過程另修正清理拖慢驗證與一處 LOH。兩位獨立審查員核准，另修 16 項。
- **Wave 33**（2026-12-26，ADR-048、049）：Dependabot 上線（每週一開 PR、不自動合併，處理步驟在 SOP-12）；斷言套件換成 AwesomeAssertions；加入 CodeQL、Trivy 設定掃描、zizmor 與「機密不得寫進 ConfigMap」檢查；CI 拆成平行工作，整條 pipeline 由最長 443 秒降到 171 至 198 秒，檢查不變。`main` 禁止強制推送與刪除。
- **Wave 34**（2026-12-26，PR #13～#16，ADR-050～053）：
  - 效能門檻進 CI（`.github/workflows/perf.yml`）：每請求成本嚴格；短負載看各類型請求的中位數，P95／P99 只警告。先後試過 P99、P95，都會被共用機器的停頓誤報。2026-12-27 以正常版 20 次收緊上限：signature P50 4.4ms、bearer P80 3.5ms、其餘 P50 3ms；三種故意變慢版 9 次全擋。
  - API 每副本 1 → 2 顆 CPU（保留 100m → 1 顆）：單一副本可持續約 3,125 → 9,537 RPS，規劃值 2,000 → 5,000。
  - 修正兩處 LOH 配置：EF 每個指令最多 50 筆、用量每 50 筆寫一次 Redis。
  - 外部審查四點：IdP 沒登出時告知使用者、README 範例密碼拒絕啟動、部署檔不得開啟開發模式、設計文件寫明驗證不寫 outbox。
- **Wave 35**（2026-12-26～27，ADR-054）：效能寫法教學（`docs/performance-patterns.md`）與寫程式前的規則（`.claude/references/dotnet/performance.rule.md`）；只改 `docs/`、`tasks/`、`.claude/references/` 時，CI 與 pre-push 只跑靜態檢查。
- **Wave 36**（2026-12-27～28，ADR-055，PR #22）：停用 P-256。請求簽章只收 P-384（`eb326be`），登入權杖不收 ES256，也拒絕以 P-256 金鑰簽章的權杖（`3d1dfb5`）。驗章變慢，單一副本混合流量上限 3,906 RPS，規劃值改為每副本 2,000；CI 的簽章 P50 上限改為 6ms（ADR-056，暫定）。關機前寫完用量遙測，API 與管理介面的 Pod 盡量分散到不同節點（`e7fc985`）；`deploy/k8s/verify-local.sh` 在真叢集全部通過，含 CPU 保留 1 顆後的滾動更新。
- **公開 repo 整備**（2026-12-25）：Apache-2.0、SECURITY.md（GitHub 私下回報）、README 門面、`tasks/README.md`；`SignatureValidation:AllowedAuthorities` 寫錯拒絕啟動、未設定警告；live E2E 用獨立環境並停用自己建立的 scope。
- **CI 修復**（`51d2c56`、`fe3f398`、`dd28d57`）：2026-07-26 起 CI 多數為紅而未被記錄，三層根因（弱點套件被本機 no-op restore 掩蓋、SDK 漂移、Linux 時鐘精度）皆已修正。

**驗收證據**：full gate 綠（後端測試 1,465 passed，略過的 1 條是效能 smoke），`main` 在 `69be09b` 三個工作流程全綠；實機以 compose 走完「建立租戶 → consumer → 金鑰 → 驗證 → 撤銷 → 拒絕 → 稽核」；整套以 compose `app` profile 起動後，`npm run test:e2e:live`（金鑰與團隊流程）及 `test:e2e:oidc`（真 Keycloak）以真瀏覽器通過；`deploy/k8s/verify-local.sh` 在真叢集全部通過；效能數字見 `docs/verification-matrix.md` 第 19f 項。

- **2027-01-01**（PR #24～#26、#28、#29，ADR-057～059）：修正前端套件弱點；刪除開發前文件；`validate-key` 必填 `environment` 並強制檢查；看板與六個技能退役，改以計畫、垂直切片與 PR 開發。
- **2027-01-01**（PR #31 `1898069`，ADR-060、061）：`docs/api/` 放兩份由程式產生並由測試驗證的 OpenAPI，加上串接指南與五張循序圖；分支規則改為小改動直接推 `main`。
- **2027-01-01**（PR #32、#33 與 AI 代理人的 PR，ADR-062）：OpenAPI 說明每個錯誤碼怎麼處理並附範例、本機練習環境（`samples/sandbox/`）；修正 OIDC 下名稱只差大小寫的 claim 會蓋過角色與租戶；AI 代理人可代表本人查詢與管理 `Sandbox` 金鑰，預設關閉。第 2 階段（正式環境變更與人工核准）未排程。
- **2027-01-01～02**（PR #34～#37、#39，ADR-063）：上線預設值（金鑰效期 180／90 天、安全事件保留 365 天）；Grafana 儀表板；照 SOP-01 在本機叢集演練三次並修正缺漏；`amqps` 一律加密並檢查憑證簽發者；可選部署元件 `private-ca`；拒絕啟動時容器會結束。下一步是找測試環境，照 SOP-01 部署。

## 待驗證

- 一般互動式 Codex session 首次載入或 hook definition 變更後，仍須由使用者在 Codex `/hooks` 檢視並 trust。
- 尚未部署到使用者的實際環境：Ingress、憑證、真實 IdP、Gateway 整合、真實 webhook 與 GeoIP 資料未驗證。`deploy/k8s/components/web-ingress` 只驗過渲染。
- 每副本 2,000 RPS（ADR-055）來自本機量測，正式環境依 SOP-11 驗證；資料庫會先成為瓶頸。

## 已嘗試且失敗的方法

- 以「連續通過的最高階」比較容量：偶發停頓會讓單次結果差一倍。重複三次，並同時看固定流量下的 P99。
- `until ! pgrep -f "<腳本>"` 等待背景指令：會比對到自己而永不結束。長指令在前景跑。
- 多條 worktree 同時跑 `scripts/ci-checks.sh full`：共用 `$TMPDIR/ci-checks-coverage` 會互刪，每條線要設自己的 `TMPDIR`。
- 偵測引擎分批讓出時間：各量三次，差異都在誤差內，已撤回（ADR-052）。
- 經 nginx 量 13,000 RPS 的超載：量測用的 nginx 先撐不住，出現 502／504；直連 API 正常。

## 待裁決

> 前三項協調者已依委派先行決定並實作，使用者可推翻；其餘為規格既有的開放題。

- **輪替寬限期內的金鑰被偵測到異常**：目前不鎖、發 Critical 通知由人撤銷。替代方案是自動撤銷（較安全，但誤判會立即中斷未換鑰的客戶端）。
- **預設限流**：每小時 10,000 次、100 RPS、突發 150（取自 api-spec 範例）。
- **Active 上限只約束新建**：恢復與解鎖可暫時超過 10 把。
- **團隊註冊的 scope 須經平台核可**（ADR-035 §6）：名稱全域唯一，未核可等同可跨租戶搶註。
- **只有要求到別的團隊擁有的 scope 才需要授權**（ADR-035 §3）：調整了 ADR-027 Rule 4「所有新建金鑰必帶 GrantId」。
- **持有任一需簽章 scope 的 Bearer 金鑰整把拒絕**（ADR-037 §2）：事後開啟要求時影響範圍大於該 scope，介面會先顯示受影響數量。

## 下一步（每項獨立可中斷）

1. **上線準備**：依 `docs/sop/README.md` 的上線檢查表逐項完成；「待負責人確認的預設值」要由使用者或負責人決定。多數項目需要 IdP、Gateway、維運與資安配合。
2. **Gateway 處理租戶暫停**：訂閱 `TenantSuspended`、`PlatformSettingsChanged` 清除快取，並處理 `TENANT_SUSPENDED`（`docs/sop/sop-04-gateway-integration.md` 步驟 13）。否則暫停租戶要等快取過期才生效。
3. **正式 Gateway 配合請求簽章**：Gateway 不在本 repo，須依 `docs/design/api-spec.md` §4.1 的義務清單修改（自行計算內容雜湊、固定主機名稱、路徑解讀與上游一致、驗證通過才轉發），參考 `samples/request-signing/csharp/Gateway/`。
4. **接上公司 IdP**：依 `docs/sop/sop-02-identity-provider.md`；不需改程式。
5. **首次實際部署**：依 `docs/sop/sop-01-first-deployment.md`。
6. **目標環境的容量驗證**：依 `docs/performance.md`「上線前仍須在目標環境驗證」；CI 只擋每請求成本變高與明顯變慢，熱路徑或背景工作變更後仍要重跑 `perf/run.sh`，含 `allocations`。
7. **Team Access 未做項**：申請與核准的通知（OQ3）、移除 scope、授權定期審查，皆待真實需求。
8. **ADR-026 Phase 2 Codex custom agents（Phase 0＋1 已於 2026-07-11 完成）**：在 **Codex session** 新增 `.codex/agents/{explorer,executor,reviewer}.toml`（必填三欄；Explorer／Reviewer 綁 read-only `sandbox_mode`）；model／reasoning 綁定須先過 capability-class eval（ADR-026 Rule 6），eval 前省略即繼承 parent＝誠實 role-only。exit gate 活體驗證：三角色 discovery、錯誤 role name fail-loud、read-only 角色故意寫入被拒、capability mode 明確輸出——此驗證只能在 Codex surface 執行，Claude Code session 勿代跑勿宣稱。Phase 3 routing replay 須等 Phase 2。
9. **Agent Engineering Kit Phase 0（未排程，須使用者指示後開始）**：依 ADR-025 Decision §5 盤點現有 hooks／skills／rules／templates／gates，逐項分類 Core／Stack Profile／Project Overlay，並以反向搜尋列出 domain coupling；只產 inventory 與排除清單，不搬檔、不建 kit repo、不實作 installer。Codex adapter 部分須引用 ADR-026 capability audit，不重複判定。
10. **資安低風險項（未做）**：見 `docs/standards/README.md`「還差什麼」與 `tasks/todo.md`「規範符合性改善」。
11. **觸發制（勿提前實作）**：見 `tasks/todo.md`「觸發制擱置項」段；checkpoint 分流規格見 ADR-021 §2。

## 工作區狀態警告

- `.agents/skills/tessl__*`、`.tessl/`、`tessl.json`、`.claude/parked/`：依 `tasks/archive/process-improvement-plan.md` §9.3 D-2 裁決維持 untracked，不要 `git add`。
- GitHub Actions 的 checkout、setup-dotnet、setup-node 以 v4 的 commit SHA 固定，有 Node.js 20 淘汰警告，非阻塞；升版時連同註解的版本一起改。
- 2026-12-24 failure triage：無 REPEAT；lessons 達 20 條門檻，歸檔 1 條（JWT claim 改名，已由授權測試涵蓋），active=19。
- 2026-12-24 failure triage（Wave 25）：無 REPEAT；lessons 22 條，歸檔 2 條（防線已在建置設定與共用測試元件），active=20，其餘皆為無法機械化的行為紀律。
- 2026-12-26 failure triage（Wave 34）：REPEAT 為 heredoc、zsh `==` 展開等，都已有 hook 擋下，不另立案；lessons 21 條，歸檔 2 條（zsh `status`、管線右側的 `while`，後者新增 lint），active=19，其餘無法機械化或只落在派工範本，依 ADR-019 不歸檔。
- `perf/results/` 的原始量測只在本機（不進版控）：`w33-*`、`edge-*`、`cpu2-*` 是 Wave 34 的依據。

## 如何接上

> 2026-07-12 起協調者由其他具備 Orchestrator 角色能力的常設模型接任（Fable 5 退場）——憲章 §1 明文規則 (ii) 保證本節流程不因模型更替而變；使用者側的操作方式見 `docs/user-guide.md`（被問「怎麼用」時指過去，勿臨場重寫）。

新 session 讀本檔即知全貌，改動從 `main` 開短分支；`docs/orchestration.md` 是協調憲章，ADR 總覽見 `docs/adr/README.md` 索引，`tasks/archive/process-improvement-plan.md` §1–§9 是歷史盤點紀錄（非必讀）。Claude Code／Codex 由各自 config 呼叫 `scripts/agent/hook.py` `session-context`，自動注入 must-read 與 `tasks/lessons/` active 教訓；Codex hook hash 變更後先在 `/hooks` trust。每條新檢驗記得「綠＋故意紅」；phase 收尾更新本檔前先跑 `scripts/failure-triage.sh` 並處置 REPEAT，**同一時機巡活帳面（`tasks/todo.md` 為主）把已結案項移至 `tasks/archive/`（ADR-028 決策 §2）**；報表末行同時判定 lessons triage 門檻（active ≥ 20 即依 `tasks/todo.md` 常設觸發條款執行 lessons triage）。取證輸出衛生（2026-07-12 token 分析裁決）：review／診斷用 `git show --format=` 或 `git diff` 避免重印 commit message；`failure-triage.sh` 每輪只跑一次並以 grep 直取 REPEAT 與 lessons 判定行；本檔「已完成」欄維持最近 ~10 項、triage 紀錄維持最近 3 輪，落帳時同步汰舊。
