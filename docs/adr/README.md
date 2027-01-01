# ADR 索引

> 一行一 ADR：編號、Accepted 日期、標題。本檔只承載導覽資訊，不複寫決策內容；「現行裁決是什麼」以各 ADR 本文為權威。
>
> 維護規則（`docs/adr/adr-028-knowledge-ledger-lifecycle-and-adr-index.md` 決策 §1）：新 ADR Accepted 的同 commit 必須在此加列；一致性由 `scripts/adr-lint.sh` 檢查 8 機械化（雙向：檔案缺列＝紅、列指向不存在的檔案＝紅）。

| ADR | Accepted | 標題 |
|---|---|---|
| [001](adr-001-tech-stack.md) | 2026-04-03 | 技術選型（Technology Stack） |
| [002](adr-002-project-structure.md) | 2026-04-03 | 專案結構（Project Structure） |
| [003](adr-003-error-handling-and-cross-bc-contracts.md) | 2026-04-30 | 錯誤處理與跨 BC Contract 決策 |
| [004](adr-004-failure-shape-and-claude-md-alignment.md) | 2026-05-01 | Failure 形狀單欄位定案 與 CLAUDE.md 對齊 |
| [005](adr-005-primary-constructor-as-default-injection.md) | 2026-05-01 | Primary Constructor 為預設「依賴注入」方式，field-based injection 為例外 |
| [006](adr-006-status-enum-pascalcase-and-wire-format.md) | 2026-05-02 | 狀態 enum 採 PascalCase + JsonStringEnumConverter 統一 wire format |
| [007](adr-007-process-governance.md) | 2026-07-04 | 治理規則正式化：ADR 為唯一通道、同步同 commit、lessons 分類、協調憲章納管 |
| [008](adr-008-learning-loop-injection-and-pending-lessons.md) | 2026-07-04 | 學習迴圈機械層重設計：session 注入有界化、pending-lessons 管線退役 |
| [009](adr-009-traditional-chinese-and-zh-lint.md) | 2026-07-04 | Repo 文件語言規範：正體中文 + 簡體字機械化防線（zh-lint） |
| [010](adr-010-norm-doc-discovery-wiring.md) | 2026-07-04 | 規範文件可發現性接線：新規範文件必須同 commit 接上自動載入面 |
| [011](adr-011-naming-rules-editorconfig-enforcement.md) | 2026-07-04 | 命名規則機械化：`.editorconfig` `dotnet_naming_*` + `EnforceCodeStyleInBuild` |
| [012](adr-012-charter-amendments-external-adoption.md) | 2026-07-05 | 憲章修訂：unverified_success 條款、並行派工規則、checkpoint 加欄、冷啟動 prompt、TBD 分支紀律 |
| [013](adr-013-content-tiering-and-injection-slimming.md) | 2026-07-05 | 內容分級（四級載入制度）與注入瘦身：session 固定成本治理 |
| [014](adr-014-handler-coverage-gate.md) | 2026-07-05 | Handler coverage gate — DoD「≥ 80%」門檻機械化與度量解讀固化 |
| [015](adr-015-dependency-vulnerability-audit-gate.md) | 2026-07-05 | 依賴弱點 audit gate — NU1903/NU1904 升為 build error 並消除既有 High 弱點 |
| [016](adr-016-roslyn-analyzer-gate.md) | 2026-07-05 | Roslyn analyzer gate — 語意層程式碼品質檢驗從 AI review 移交編譯器 |
| [017](adr-017-key-hash-hmac-and-hotpath-contract.md) | 2026-07-05 | 金鑰儲存雜湊改用 HMAC-SHA256 + pepper，並固化驗證熱路徑合約 |
| [018](adr-018-failure-triage-and-observations-retirement.md) | 2026-07-05 | 學習迴圈回饋化：failures triage 義務與 observations 除役 |
| [019](adr-019-token-economy-charter-rules.md) | 2026-07-05 | 憲章 token 經濟條款：四條反模式對策升為 §5 可打勾規則 |
| [020](adr-020-outbox-minimal-event-publication.md) | 2026-07-05 | 事件發佈最小落地：Transactional Outbox（同交易收割 Domain Events），Relay 後置 |
| [021](adr-021-shared-state-files-team-scale.md) | 2026-07-06 | 共享狀態檔的團隊尺度：lessons 一檔一教訓拆分，checkpoint／progress 分流規格先行 |
| [022](adr-022-bdd-requirement-type-routing.md) | 2026-07-06 | BDD 需求類型分流：既有行為變更、缺陷再現與行為移除的場景修訂流程 |
| [023](adr-023-cross-harness-hook-and-skill-parity.md) | 2026-07-10 | Claude Code 與 Codex 共用 hook 核心及 skill 單一來源 |
| [024](adr-024-control-plane-jwt-auth-and-actor-propagation.md) | 2026-07-10 | Control Plane JWT 認證與 Actor 傳遞：AuthToken 基礎設施最小落地 |
| [025](adr-025-agent-engineering-kit-cross-project-portability.md) | 2026-07-11 | AI Agent Engineering Kit 跨專案可攜化與分階段發佈 |
| [026](adr-026-role-based-model-routing-and-codex-subagents.md) | 2026-07-11 | 角色型模型路由與 Codex Subagent Adapter |
| [027](adr-027-team-access-bc-and-sharedkernel-contract.md) | 2026-07-11 | Team Access BC 落地形態與 SharedKernel 契約 |
| [028](adr-028-knowledge-ledger-lifecycle-and-adr-index.md) | 2026-07-12 | 知識帳面生命週期：ADR 索引機械化、phase 收尾清掃義務、plan 檔退役歸檔 |
| [029](adr-029-validation-funnel-execution-side.md) | 2026-07-26 | 驗證漏斗執行側與 pepper 邊界：漏斗一律在金鑰管理系統內執行 |
| [030](adr-030-discovery-freeze-scoped-lift.md) | 2026-07-26 | Discovery 凍結的範圍化解除：規格已產出但場景從未產出的 BC |
| [031](adr-031-shared-web-boundary-project.md) | 2026-12-23 | 共用 HTTP 邊界專案 SharedWeb：錯誤信封單一來源與各 BC 自有映射 |
| [032](adr-032-outbox-relay-and-event-consumers.md) | 2026-12-23 | Outbox Relay 與事件消費端：自有 outbox 表經 MassTransit 發佈至 RabbitMQ |
| [033](adr-033-control-plane-queries-authz-concurrency.md) | 2026-12-23 | Control Plane 收尾：查詢端點場景解凍、租戶授權邊界、並行衝突語意 |
| [034](adr-034-admin-console-and-deployment.md) | 2026-12-23 | 管理介面與部署形態：Nuxt BFF、補充查詢端點、容器化與 K8s |
| [035](adr-035-team-access-authorization-and-cascade.md) | 2026-12-23 | Team Access 餘題定案：團隊管理者授權、scope 歸屬、級聯撤銷 |
| [036](adr-036-oidc-identity-provider.md) | 2026-12-23 | 外部身分提供者：API 以 OIDC 金鑰驗章，管理介面走授權碼流程 |
| [037](adr-037-http-message-signatures.md) | 2026-12-23 | 請求簽章：RFC 9421 非對稱簽章金鑰，由 scope 決定是否強制 |
| [038](adr-038-hotpath-capacity-and-overload.md) | 2026-12-24 | 驗證熱路徑的容量與超載行為 |
| [039](adr-039-security-hardening-and-platform-settings.md) | 2026-12-24 | 資安測試後的收斂：輪替、暫停與收回的語意，平台設定，安全事件 |
| [040](adr-040-security-alerts-metrics-export-and-suspension-level.md) | 2026-12-24 | 安全事件告警、指標匯出，以及暫停的權限分級 |
| [041](adr-041-machine-roles.md) | 2026-12-24 | 系統帳號角色拆分：驗證、洩漏通報、鎖定各用各的 |
| [042](adr-042-management-api-rate-limit.md) | 2026-12-24 | 管理 API 限速：依登入者與來源，在每個副本上執行 |
| [043](adr-043-logout-revokes-the-token.md) | 2026-12-25 | 登出使權杖立即失效：API 端的作廢名單 |
| [044](adr-044-compromise-signals-and-response.md) | 2026-12-25 | 外洩跡象與處置：強制登出、告警、金鑰效期與閒置金鑰 |
| [045](adr-045-token-and-sign-in-hardening.md) | 2026-12-25 | 權杖與登入收緊：依 RFC 與 ASVS 補上的檢查 |
| [046](adr-046-audit-retention.md) | 2026-12-25 | 稽核有保存期限：期限內不可刪，到期只能經由資料庫函式刪除 |
| [047](adr-047-pepper-rotation-key-length-and-internal-tls.md) | 2026-12-25 | pepper 可更換、金鑰加長、API 內建 HTTPS |
| [048](adr-048-assertion-library-awesomeassertions.md) | 2026-12-25 | 測試斷言套件改用 AwesomeAssertions |
| [049](adr-049-security-scanning-and-parallel-ci.md) | 2026-12-25 | 源碼與部署設定的資安掃描，CI 拆成平行工作 |
| [050](adr-050-performance-gate-in-ci.md) | 2026-12-26 | 效能門檻進 CI：每請求成本嚴格把關，延遲只抓明顯變慢 |
| [051](adr-051-ci-short-load-judged-by-p95.md) | 2026-12-26 | CI 短負載改以 P95 判定 |
| [052](adr-052-api-cpu-headroom.md) | 2026-12-26 | API 每副本給 2 顆 CPU |
| [053](adr-053-ci-short-load-judged-by-medians.md) | 2026-12-26 | CI 短負載改以各類型的中位數判定 |
| [054](adr-054-documents-skip-build-and-tests.md) | 2026-12-26 | 只改文件時不跑建置、測試與源碼掃描 |
| [055](adr-055-retire-p256-use-p384.md) | 2026-12-27 | 停用 P-256：請求簽章改用 P-384，權杖不收 ES256 |
| [056](adr-056-ci-signature-p50-limit-for-p384.md) | 2026-12-28 | CI 短負載的簽章 P50 上限改為 6ms |
| [057](adr-057-documents-kept-to-what-code-cannot-say.md) | 2027-01-01 | 文件只寫程式碼說不出來的事 |
| [058](adr-058-validate-key-checks-the-environment.md) | 2027-01-01 | 驗證端點強制檢查金鑰的環境 |
| [059](adr-059-vertical-slices-without-the-kanban.md) | 2027-01-01 | 以垂直切片開發，看板與上游設計技能退役 |
| [060](adr-060-openapi-generated-and-verified.md) | 2027-01-01 | OpenAPI 由程式產生，並由測試驗證 |
| [061](adr-061-small-changes-go-straight-to-main.md) | 2027-01-01 | 小改動直接推 main，較大的變更才開 PR |
| [062](adr-062-ai-agents-act-for-a-person-within-limits.md) | 2027-01-01 | AI 代理人代表人操作管理 API，權限另外限縮 |
| [063](adr-063-launch-defaults.md) | 2027-01-01 | 上線預設值：金鑰效期縮短，安全事件保留一年 |
