# Todo — 開放項登記簿

## 讓 AI 更容易串接 — 進行中（使用者 2027-01-01 核准第一批）

API 行為不變。

- [x] OpenAPI 列出每個錯誤碼的原因、下一步與能不能重試；漏寫時測試失敗
- [x] OpenAPI 的請求與成功回應加上範例；範例不符合結構時測試失敗
- [x] 一個指令啟動練習環境：測試租戶、Consumer、簽章金鑰、參考 Gateway 與假的業務 API
- [x] 串接指南加上以上三項的用法，以及「給 AI 代理人的金鑰怎麼設定」

## AI 代理人操作管理 API，第 1 階段 — 設計與場景已核准（使用者 2027-01-01）

範圍已核准（使用者 2027-01-01）：查詢，以及管理 `Sandbox` 金鑰；不含稽核查詢。實作前先寫 ADR-062。

**設計**
- AI 使用自己的 OAuth client，由人登入授權。系統看權杖的 `client_id`（沒有時看 `azp`）分辨是哪個 client。
- 設定分別列出「人用的 client」與「AI 的 client」。預設關閉；啟用後，人員權杖的 client 不在任一份清單就回 401。
- AI 只能代表 `TenantAdmin` 與 `Consumer`，原有的租戶與 Consumer 限制照舊。
- 端點預設不開放給 AI，逐一標明才開放，並寫進 OpenAPI。
- 稽核的操作者仍是本人，另外記錄 AI 的 client。

**開放的操作**
- 查詢：scope、金鑰政策、Consumer、金鑰、金鑰的存取策略。
- `Sandbox` 金鑰：建立、輪替、暫停、恢復、撤銷。
- 不開放：IP 白名單與限流變更、團隊與授權、稽核、告警、所有平台端點。

**場景（依序實作）**
- [x] 1. AI 代表租戶管理員查詢金鑰列表 — 成功
- [x] 2. AI 呼叫沒有開放的端點 — 403 `AGENT_NOT_ALLOWED`
- [x] 3. AI 代表平台管理員或資安管理員 — 403 `AGENT_NOT_ALLOWED`
- [x] 4. 啟用後，人員權杖來自未登記的 client — 401
- [ ] 5. AI 建立 `Sandbox` 簽章金鑰 — 成功，稽核同時記錄本人與 AI
- [ ] 6. AI 建立 `Production` 金鑰 — 403 `AGENT_SANDBOX_ONLY`，沒有建立金鑰
- [ ] 7. AI 建立 Bearer 金鑰 — 403 `AGENT_SIGNATURE_KEY_ONLY`，沒有建立金鑰
- [ ] 8. AI 輪替、暫停、恢復、撤銷 `Sandbox` 金鑰 — 成功
- [ ] 9. AI 對 `Production` 金鑰做同樣操作 — 403 `AGENT_SANDBOX_ONLY`，狀態不變
- [ ] 10. AI 輪替 `Sandbox` 的 Bearer 金鑰 — 403 `AGENT_SIGNATURE_KEY_ONLY`
- [ ] 11. AI 用完自己的呼叫額度 — AI 回 429，本人仍可操作
- [ ] 12. 本人被強制登出 — 代表本人的 AI 權杖同樣失效
- [ ] 13. 新端點沒有標明開放時，AI 不能呼叫（結構測試）

## 規範符合性改善 — 2026-12-25 完成（Wave 32），剩餘項未排程

對照與判定見 `docs/standards/README.md`「還差什麼」。審查留下的小項：
- 縮短稽核期限的通知改由 `PLATFORM_SETTINGS_CHANGED` 的消費端發送：可重試，也不需要 `CancellationToken.None`。
- 啟動檢查資料庫帳號時，`pg_has_role` 改用 `MEMBER`：抓得到 NOINHERIT 但可 `SET ROLE` 成擁有者的帳號。
- SOP-08 D 段（稽核被提前清除）尚未演練。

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

## Non-blocking follow-ups（已登記，未排程）

- 稽核匯出內容存在資料庫（`AuditExportChunks`；每租戶同時 3 筆、每筆上限 10 萬列、保留 7 天）；量大時改外部物件儲存。
- 稽核搜尋每次計算總數，成本隨租戶資料量線性成長（9.6 萬筆約 43ms）；變慢時改為估計值或只算到上限。
- CI 的簽章 P50 上限 6ms 是暫定值（11 次數據）：P-384 正常版滿 20 次、跨至少 2 天後檢討，只能收緊（ADR-056 Rule 2）。資料在各次執行的 artifact，保留 30 天。
- 驗章每次重新載入公鑰（P-384 約 600 µs）；簽章容量不足時再評估快取，須另開 ADR（ADR-055 Alternative E）。
- 偵測引擎每 10 秒對每把活躍金鑰送兩個 Redis 指令，該秒 CPU 明顯飆高；2 顆 CPU 有餘裕吸收，分批讓出時間的改法量不出差異而未採用（`docs/adr/adr-052-api-cpu-headroom.md`）。活躍金鑰大增時再處理。

- Value-level secret redaction coverage could be extended for additional token shapes:
  - Slack tokens: `xoxb-` / `xoxp-`
  - GitLab personal access tokens: `glpat-`
  - AWS secret access keys require a separate design decision because they lack a stable prefix and may cause false positives.
- `scripts/agent/hook.py` `observe-tool-failure` writes `tool_use_id`, `duration_ms`, and `is_interrupt` to `failures.jsonl`, but lessons do not include those trace fields. Consider adding them only if failure-to-lesson traceability becomes useful.
- `scripts/agent/hook.py` `session-context` malformed JSON fallback：payload 無法解析時 `session_id` 為空，仍會保守注入 lessons；這是既有語意，只有需要更嚴格 hook failure semantics 時才重議。
- Lessons triage 常設觸發：`tasks/lessons/` 內 `status: active` 檔案數 ≥ 20、或 phase 收尾時，盤點 active 條目可否機械化（腳本/lint/gate），可機械化者落地後改該檔 frontmatter 為 `status: archived`（判準：`docs/adr/adr-013-content-tiering-and-injection-slimming.md` 決策 (b)；載體見 `docs/adr/adr-021-shared-state-files-team-scale.md`）。門檻 2026-07-10 使用者裁決（D4）自 15 調升 20：triage 第四輪後不可歸檔的習慣型地板為 15 條，原門檻永久到期、失去鑑別度；機械判定見 `scripts/failure-triage.sh` `report_lessons_count` 段（矩陣 19e）。
- ADR-004 允許 ILogger 邊界清單第 6 類（Infrastructure ApiClient，`LoggerBoundaryTests` 與 `exceptions.rule.md` §B 已實質採用）待正名——掛到下一份錯誤處理相關 ADR，不單開。
- zh-lint 掃描範圍僅及 `git ls-files`（index）：新檔在 `git add` 前的工作期不可見——commit gate 不受影響（staged 即可見），已於 2026-07-11 ADR-026 commit 實際發生一次（pre-stage 手動跑 lint 未見 untracked ADR）。若要擴大掃描範圍到 untracked 檔屬 ADR-009 範圍變更，須開新 ADR。（原 plan 檔 §8.3 低優先開環觀察，2026-07-12 依 ADR-028 遷入）

## 觸發制擱置項（GPT-5.6 回饋處置 2026-07-10；觸發成立前勿動）

- Tessl eval harness 擱置：維持 untracked、不入 git、不寫進驗證矩陣（2026-07-04 使用者裁決 D-2，紀錄見 `tasks/archive/process-improvement-plan.md` §9.3；相關檔案 2026-07-10 起收納 `.claude/parked/`）——**觸發：真需要跨模型 skill eval 時再議**。（2026-07-12 依 ADR-028 自 plan 檔遷入）
- commit trailer 的 CI 端覆核：CI 對 base..head 逐 commit 驗 `Spec-change:`——**觸發：首次觀察到 `--no-verify` 或未裝 hook 的繞過事故**（矩陣 9g 殘餘風險現況為知情接受）。
- ci-checks scope 分級（docs-only 降級，2026-07-10 登記）：`scripts/ci-checks.sh` 內建 diff 分類器——push range 變更檔案全部命中保守 allowlist（`docs/**`、`tasks/**`、根層 `*.md`；`backend/**` 與 `.feature` 一律排除）才以 fast 取代 full，任何存疑一律 full。落點必須在 ci-checks.sh 本體而非 ci.yml（維持「本機 pre-push 與 CI 同一支腳本」不變式）；上線需矩陣同步＋綠與故意紅驗證（誤分類靜默跳過 build＝自製死防線，比慢更糟）——**觸發：純文件 push 頻率有痛感（如連續數日每日多次）**；先行更高 ROI 替代：#23 Testcontainers `.WithReuse(true)`。

## Multi-agent review (2026-04-30) — 開放項（原編號保留）

A 4-agent parallel review (security / architecture / tests / `.claude` consistency) was run against `backend/`, `.claude/`, `docs/`. Findings cross-referenced against `docs/design/prd.md`, `docs/design/api-spec.md`, the design documents of that time, and current BDD scenarios. 標記：🐞 real drift、🏗️ scaffolding（spec/BDD 已規劃）、☁️ out-of-scope。已結案項（#1–3、5、6、9–13、19、20、35–37、39；2026-12-23 另結 #4、7、8、14–18、21–28，見 `tasks/archive/todo-closed-2026-12-23.md`）與歷史行動序列見 `tasks/archive/todo-closed-2026-07-10.md`。

### F. Out of this service's scope ☁️

29. **HTTPS redirect / HSTS** — `prd.md` R-SEC-04 mandates HTTPS; TLS for consumers terminates at the API Gateway (`docs/sop/sop-04-gateway-integration.md`). This service runs behind it.
30. **Per-tenant rate limiting and burst control** — Rate limiting and quota enforcement on API keys belong to the API Gateway (`docs/sop/sop-04-gateway-integration.md` 步驟 9). `RateLimitConfig` is part of `AccessPolicy` but enforcement happens at the Gateway. Do **not** enforce per-key or per-tenant limits in this service. (The management API's own limit per signed-in user is a different thing: `docs/adr/adr-042-management-api-rate-limit.md`.)
31. **CORS** — Gateway boundary concern; not configured here intentionally.

### G. Already logged elsewhere (kept here for cross-reference) ℹ️

32. Slack `xoxb-`/`xoxp-`, GitLab `glpat-` token shapes not yet covered by hook redaction. (See Non-blocking follow-ups above.)
33. `observe-tool-failure` trace fields (`tool_use_id`, `duration_ms`, `is_interrupt`) not mirrored in lesson records. (See Non-blocking follow-ups above.)
34. `session-context` malformed-payload fallback semantics. (See Non-blocking follow-ups above.)

