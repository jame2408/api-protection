# Todo — 開放項登記簿

## 規範符合性改善 — 使用者 2026-12-25 核准（D1–D7 依建議）

來源：對照官方原文的三線查核（登入授權 83 條、簽章密碼學 90 條、控制措施與法規 200 條）。適用範圍（使用者裁決）：非公務機關、不處理信用卡；台灣防護基準「高」級為自願目標，個資法適用，PCI DSS 僅參考。

**裁決**
- D1 叢集內加密：API 支援 HTTPS（可選 component）、明文時啟動警告、手冊容許改用 service mesh。
- D2 稽核保存：平台設定，預設 3 年、下限 1 年，到期由專用角色整批刪除並留紀錄（新 ADR，改 WORM 規則）。
- D3 稽核保留姓名，寫明目的並隨 D2 到期刪除。
- D4 安全事件預設 90 → 185 天。
- D5 上線前變更金鑰：pepper 帶版本可輪替；隨機段 16 → 20 bytes（新 ADR）。
- D6 刪除 PRD R-ROT-03 的 90 天強制輪替，改為可設定的效期上限（預設 365 天，可依環境分設）。
- D7 對稱金鑰登入模式：非開發環境警告，不禁止。

**W-A 文件與 SOP**：SOP-12／13 輪替說明（新金鑰沿用原到期日）；SOP-02 人員登入政策（MFA、密碼依 NIST 800-63B-4、附防護基準替代填法、關閉 implicit 與 password grant）；SOP-08／09 通報時限、證據保全、IdP 金鑰外洩；TLS 版本與套件；個資清冊並更正「不存個人資料」與 email；密碼學清冊與後量子計畫；規範對照表進 `docs/`；備份 image 固定 digest；弱點掃描看執行日期；API 的 http 不轉址。
**W-B 小型強化**：401／403 的 `WWW-Authenticate`；issuer 比對；`typ` 檢查；ID token 驗簽；登入端點擋跨站；`max_age`；client 認證方式依 metadata；`Cache-Control: no-store`；JSON 日誌；webhook 不跟隨轉址；不安全設定的啟動警告；NuGet 鎖定檔與 SBOM；稽核寫入失敗的指標與告警，已放棄的稽核事件不自動刪除；讀取稽核留紀錄。
**W-C 外洩跡象與處置**：強制登出某人（`sub` ＋時間，新 ADR）；已登出權杖被使用的告警；金鑰到期前通知；效期上限設定（D6）；久未使用通知，可選自動暫停。
**W-D 資料保存**：D2、D3、D4；`SecurityAlerts` 與匯出工作列的期限。
**W-E 金鑰與傳輸**：D1、D5。

**驗收**：各批完整測試、實機濫用測試、Fable 核准；全部完成後重跑整套負載與壓力測試（`docs/performance.md`），與 `cf37f0b` 交錯對照。

**不照做（附理由寫進對照表）**：強制密碼複雜度與 90 天更換；驗證失敗鎖來源或金鑰；另加閒置計時器；應請求立即刪除期限內的稽核；強制 `at+jwt`；DPoP／mTLS 綁定；內建 `security.txt`。

## 角色型模型路由與 Codex Subagent Adapter — 開放（ADR-026）

- 決策：`docs/adr/adr-026-role-based-model-routing-and-codex-subagents.md`。
- Phase 0 capability audit：✅ 2026-07-11 完成 — `docs/agent-capability-matrix.md`。判定：Claude Code CLI＝model-routed（本 session 機械證據）；Codex CLI／app／IDE＝能力 model-routed、repo 無 `.codex/agents/` 前運行為 role-only（官方手冊證據）；managed `spawn_agent` surface＝role-only；Gemini CLI 不可用不列級。
- Phase 1 Core charter 角色化：✅ 2026-07-11 完成 — `docs/orchestration.md` §1 改為 Script→Explorer→Executor→Reviewer→Orchestrator 角色路由表（含委派邊界＋capability mode）、§5.4 改派 Explorer、§6 冷啟動 prompt 用語同步；`AGENTS.md` 補角色路由委派指針；逐字引用者同步（CLAUDE.md ×2、user-guide、verification-matrix 執行者欄 ×3、upstream-map）；歷史紀錄（lessons／process-improvement-plan／archive／既有 ADR）依 ADR-026 保留原文。
- Phase 2 Codex custom agents：未排程；新增 explorer／executor／reviewer，模型綁定須有 eval，無 runtime 證據則標示 role-only。
- Phase 3 routing replay／故意紅：未排程，須證明角色責任、read-only 邊界與 `unverified_success` 未弱化。
- Phase 4 Claude adapter／ADR-025 kit 對齊：**部分提前**（2026-07-11 使用者裁決）——`.claude/agents/{explorer,executor,reviewer}.md` 已建（haiku／sonnet／opus 綁定，各過最小 capability-class eval，紀錄見 `docs/agent-capability-matrix.md`）；discovery＋read-only 故意紅待下個 Claude Code session（新目錄需重啟）；跨 harness fixture 對齊與 kit 收錄仍須等 Phase 2–3。

## Agent Engineering Kit 跨專案可攜化 — 開放（ADR-025）

- 決策：`docs/adr/adr-025-agent-engineering-kit-cross-project-portability.md`。
- Phase 0 可攜性盤點：未排程。
- Phase 1 第二個真實專案人工 pilot：未排程；目標專案由使用者另行指定。
- Phase 2 Installer MVP（install／check）：未排程，須等 Phase 1 exit gate。
- Phase 3 Upgrade／三方衝突保護：未排程，須等 Phase 2 exit gate。
- Phase 4 雙專案驗收與 1.0 發版：未排程，須等 Phase 3 exit gate。

> 2026-07-10 歸檔 pass（GPT-5.6 回饋處置）：本檔原名「`.claude/` Hardening — Outstanding Work」，已結案內容（hardening 七 commit、ADR-004 acceptance、coverage gate 計畫、ADR-021/022 規劃段、multi-agent review 已結案項）移至 `tasks/archive/todo-closed-2026-07-10.md`。開放項沿用 2026-04-30 multi-agent review 原編號（checkpoint 與多份 ADR 以該編號引用，不重編）。
> 2026-07-12 收尾清掃（ADR-028 首次執行）：已結案內容（Codex harness parity、Secret Scanner 批次自動撤銷、跨 harness CLI 觸發項、cross-doc sweep #38）移至 `tasks/archive/todo-closed-2026-07-12.md`。

## 上游管線 charting — 開放（2026-07-11 使用者裁決：Fable 5 視窗轉向）

- 地圖：`tasks/upstream-map.md`（destination／缺口盤點／fog／out-of-scope，單一入口）。
- 兩份 skill spec 均已落地：`tasks/specs/skill-backlog-decomposition.md`（✅ `5b7bf60`）、`tasks/specs/skill-domain-discovery.md`（✅ `4edb8ad`，故意紅＋HITL 回放通過）——**地圖兩缺口銷案**。
- 剩餘（後任協調者，非急迫）：既有兩 skill（doc-coauthoring／requirements-analysis-design）的驗證設計留在地圖 fog 欄——回放驗證方法已被兩缺口 skill 證明可行，升格時參照；其餘 fog（Discovery 解凍、方法論整併、機械化防線）維持觸發制。

## Non-blocking follow-ups（已登記，未排程）

- 稽核匯出內容存在資料庫（`AuditExportChunks`；每租戶同時 3 筆、每筆上限 10 萬列、保留 7 天）；量大時改外部物件儲存。
- 稽核搜尋每次計算總數，成本隨租戶資料量線性成長（9.6 萬筆約 43ms）；變慢時改為估計值或只算到上限。
- 驗章每次重建公鑰物件（約 88µs）；簽章容量不足時再評估快取，須處理物件不可跨執行緒共用。

- Value-level secret redaction coverage could be extended for additional token shapes:
  - Slack tokens: `xoxb-` / `xoxp-`
  - GitLab personal access tokens: `glpat-`
  - AWS secret access keys require a separate design decision because they lack a stable prefix and may cause false positives.
- `scripts/agent/hook.py` `observe-tool-failure` writes `tool_use_id`, `duration_ms`, and `is_interrupt` to `failures.jsonl`, but lessons do not include those trace fields. Consider adding them only if failure-to-lesson traceability becomes useful.
- `scripts/agent/hook.py` `session-context` malformed JSON fallback：payload 無法解析時 `session_id` 為空，仍會保守注入 lessons；這是既有語意，只有需要更嚴格 hook failure semantics 時才重議。
- Lessons triage 常設觸發：`tasks/lessons/` 內 `status: active` 檔案數 ≥ 20、或 phase 收尾時，盤點 active 條目可否機械化（腳本/lint/gate），可機械化者落地後改該檔 frontmatter 為 `status: archived`（判準：`docs/adr/adr-013-content-tiering-and-injection-slimming.md` 決策 (b)；載體見 `docs/adr/adr-021-shared-state-files-team-scale.md`）。門檻 2026-07-10 使用者裁決（D4）自 15 調升 20：triage 第四輪後不可歸檔的習慣型地板為 15 條，原門檻永久到期、失去鑑別度；機械判定見 `scripts/failure-triage.sh` `report_lessons_count` 段（矩陣 19e）。
- ADR-004 允許 ILogger 邊界清單第 6 類（Infrastructure ApiClient，`LoggerBoundaryTests` 與 `exceptions.rule.md` §B 已實質採用）待正名——掛到下一份錯誤處理相關 ADR，不單開。
- `requirements-analysis-design` skill 觸發詞與 `.feature` 凍結相撞——根治在 upstream `jame2408/agent-skills` repo 加凍結 gate，本地已在 `tasks/bdd-backlog.md` 檔頭布防；2026-07-10 起本地 SKILL.md description 已移除相撞觸發詞並明示改道 ADR-022。
- zh-lint 掃描範圍僅及 `git ls-files`（index）：新檔在 `git add` 前的工作期不可見——commit gate 不受影響（staged 即可見），已於 2026-07-11 ADR-026 commit 實際發生一次（pre-stage 手動跑 lint 未見 untracked ADR）。若要擴大掃描範圍到 untracked 檔屬 ADR-009 範圍變更，須開新 ADR。（原 plan 檔 §8.3 低優先開環觀察，2026-07-12 依 ADR-028 遷入）

## 觸發制擱置項（GPT-5.6 回饋處置 2026-07-10；觸發成立前勿動）

- Tessl eval harness 擱置：維持 untracked、不入 git、不寫進驗證矩陣（2026-07-04 使用者裁決 D-2，紀錄見 `tasks/archive/process-improvement-plan.md` §9.3；相關檔案 2026-07-10 起收納 `.claude/parked/`）——**觸發：真需要跨模型 skill eval 時再議**。（2026-07-12 依 ADR-028 自 plan 檔遷入）
- commit trailer／staged 紀律的 CI 端覆核：CI 對 base..head 逐 commit 驗 `Refactor-assessment:`／`Spec-change:`／進度檔同 commit——**觸發：首次觀察到 `--no-verify` 或未裝 hook 的繞過事故**（矩陣 9d/9f/9g 殘餘風險現況為知情接受）。
- Discovery 管道解凍：`requirements-analysis-design` skill 正式接回 BDD backlog（Example Mapping → 候選場景 → 使用者核准晉升）——**觸發：首個「repo 內無既有場景的真新需求」出現**；解除規格另開 ADR（ADR-022 明文排除範圍）。
- ci-checks scope 分級（docs-only 降級，2026-07-10 登記）：`scripts/ci-checks.sh` 內建 diff 分類器——push range 變更檔案全部命中保守 allowlist（`docs/**`、`tasks/**`、根層 `*.md`；`backend/**` 與 `.feature` 一律排除）才以 fast 取代 full，任何存疑一律 full。落點必須在 ci-checks.sh 本體而非 ci.yml（維持「本機 pre-push 與 CI 同一支腳本」不變式）；上線需矩陣同步＋綠與故意紅驗證（誤分類靜默跳過 build＝自製死防線，比慢更糟）——**觸發：純文件 push 頻率有痛感（如連續數日每日多次）**；先行更高 ROI 替代：#23 Testcontainers `.WithReuse(true)`。

## Multi-agent review (2026-04-30) — 開放項（原編號保留）

A 4-agent parallel review (security / architecture / tests / `.claude` consistency) was run against `backend/`, `.claude/`, `docs/`. Findings cross-referenced against `docs/design/prd.md`, `docs/design/api-spec.md`, `docs/design/design-doc.md`, and current BDD scenarios. 標記：🐞 real drift、🏗️ scaffolding（spec/BDD 已規劃）、☁️ out-of-scope。已結案項（#1–3、5、6、9–13、19、20、35–37、39；2026-12-23 另結 #4、7、8、14–18、21–28，見 `tasks/archive/todo-closed-2026-12-23.md`）與歷史行動序列見 `tasks/archive/todo-closed-2026-07-10.md`。

### F. Out of this service's scope ☁️

29. **HTTPS redirect / HSTS** — `prd.md` R-SEC-04 mandates HTTPS but `design-doc.md` §6.1 places TLS termination at the API Gateway. This service runs behind it.
30. **Per-tenant rate limiting and burst control** — `design-doc.md` §6.3 and §7.2.2 explicitly assign rate limiting / quota enforcement to the API Gateway. `RateLimitConfig` is part of `AccessPolicy` but enforcement happens at the Gateway. Do **not** enforce per-key or per-tenant limits in this service. (The management API's own limit per signed-in user is a different thing: `docs/adr/adr-042-management-api-rate-limit.md`.)
31. **CORS** — Gateway boundary concern; not configured here intentionally.

### G. Already logged elsewhere (kept here for cross-reference) ℹ️

32. Slack `xoxb-`/`xoxp-`, GitLab `glpat-` token shapes not yet covered by hook redaction. (See Non-blocking follow-ups above.)
33. `observe-tool-failure` trace fields (`tool_use_id`, `duration_ms`, `is_interrupt`) not mirrored in lesson records. (See Non-blocking follow-ups above.)
34. `session-context` malformed-payload fallback semantics. (See Non-blocking follow-ups above.)

