# 驗證矩陣（Verification Matrix）

> **治理聲明（descriptive，非規範本體）**：本檔是一張**登記表**——記錄「哪條規則」「由什麼機制」「在什麼時機」「由誰（腳本／哪一級模型／人）」驗證。規則本體不在此複寫，一律以指針（ADR 章節 / rule 檔 / `CLAUDE.md` 段落）標示權威來源；本檔僅描述現況、不創設新規則（比照 `docs/adr/adr-007-process-governance.md` 規則 5 對 `docs/orchestration.md` / `AGENTS.md` 的要求）。
>
> **同步義務**：任何檢驗機制新增、修改、或除役（新增測試、改 lint pattern、換 hook 邏輯）時，本表必須在**同一個 commit** 內同步更新（`docs/adr/adr-007-process-governance.md` 規則 2：規範文件修改若影響其他文件對同一規則的引用，須同 commit 修正）。
>
> 關閉 `tasks/archive/process-improvement-plan.md` §9.2 O-6（plan 檔已依 ADR-028 退役歸檔）。

---

## 主表

| # | 規則（一句話 + 權威來源指針） | 機制（確切檔名） | 時機層 | 執行者 |
|---|---|---|---|---|
| **Architecture.Tests — 14 個測試案例（6 個測試類，`BoundedContextIsolationTests` 為動態發現的 Theory + 1 個 guard `[Fact]`）** ||||
| 1 | BC 不得直接依賴其他 BC，只能透過 `SharedKernel/Contracts`（`CLAUDE.md` §Non-Negotiable Constraints「NEVER add direct BC-to-BC references」+ `docs/adr/adr-003-error-handling-and-cross-bc-contracts.md`） | `backend/tests/Architecture.Tests/BoundedContextIsolationTests.cs`（`[Theory]`，BC 名單動態發現：檔案系統掃描 `backend/src/`，現況 5 BC = 5 個測試案例；新 BC 自動納管，漏加 ProjectReference 時 `Assembly.Load` fail-loud。另 1 個 guard `[Fact]` 鎖住已知最小 BC 集合，防發現邏輯靜默失效） | push 前 / CI（`scripts/ci-checks.sh` 分段） | 腳本 |
| 2 | `Failure` 只能有 `Code` 一個公開成員，禁止加欄位（shape lock） — `docs/adr/adr-004-failure-shape-and-claude-md-alignment.md` §4 | `backend/tests/Architecture.Tests/FailureShapeTests.cs`（2 個 `[Fact]`） | push 前 / CI | 腳本 |
| 3 | BC 內 `*Handler` 的 public async 方法必回 `Task<Result<T,Failure>>`，不得為業務邏輯 `throw` — `CLAUDE.md` §4 Verification Standards「Result-only in the service layer」+ `.claude/references/dotnet/exceptions.rule.md` §A | `backend/tests/Architecture.Tests/HandlerResultReturnTests.cs`（1 個 `[Fact]`） | push 前 / CI | 腳本 |
| 4 | `Service`/`Domain`/`*Handler` 不得注入 `ILogger` — `CLAUDE.md` §4「no \`ILogger\` in Service/Domain/Handler」+ `.claude/references/dotnet/di.rule.md` §F | `backend/tests/Architecture.Tests/LoggerBoundaryTests.cs`（1 個 `[Fact]`） | push 前 / CI | 腳本 |
| 5 | 命名慣例：實作 `I*Handler` 必須命名 `*Handler`；實作 `I*Repository` 必須命名 `*Repository`；`*FailureCodes` 必須是 `static class` 且只含 `const string` — `.claude/references/dotnet/naming.guide.md` §A + `.claude/references/dotnet/exceptions.rule.md` §E | `backend/tests/Architecture.Tests/NamingConventionTests.cs`（3 個 `[Fact]`） | push 前 / CI | 腳本 |
| 6 | `*Repository` 介面方法必須回傳原始型別，禁止回傳 `Result<T,Failure>` — `.claude/references/dotnet/exceptions.rule.md` §B | `backend/tests/Architecture.Tests/RepositoryReturnTypeTests.cs`（1 個 `[Fact]`） | push 前 / CI | 腳本 |
| **`scripts/source-lint.sh` — 逐檢查段（10 個：C# method-body 語法 ×5、repo hygiene ×5，NetArchTest 與 reflection 都看不到）** ||||
| 7 | 禁止 `new Failure(...)` 直接建構，一律經 `FailureProvider.CreateFailure()`（`FailureProvider.cs` 自身豁免） — `CLAUDE.md` §4「never \`new Failure()\`」 | `scripts/source-lint.sh`（`new_failure` 檢查段） | commit 前 / push 前 / CI | 腳本 |
| 8 | Failure code 不得為裸字串，須用 `*FailureCodes` 常數 — `.claude/references/dotnet/exceptions.rule.md` §E | `scripts/source-lint.sh`（`bare_code` 檢查段） | commit 前 / push 前 / CI | 腳本 |
| 9 | `CancellationToken` 參數必須命名 `cancel`，不得是 `cancellationToken` / `ct` — `CLAUDE.md` §4「CancellationToken cancel」propagated to every I/O call + `.claude/references/dotnet/naming.guide.md` §B | `scripts/source-lint.sh`（`bad_cancel` 檢查段） | commit 前 / push 前 / CI | 腳本 |
| 9a | MSBuild `.props`/`.targets` 檔須為合法 XML（XML 註解含 `--` 會使整檔被 MSBuild 靜默跳過，NU1015） — `tasks/lessons/20260704-msbuild-xml-comment-double-dash-nu1015.md` | `scripts/source-lint.sh`（`bad_xml` 檢查段，對 `git ls-files '*.props' '*.targets'` 逐檔跑 `xml.dom.minidom.parse`） | commit 前 / push 前 / CI | 腳本 |
| 9b | repo shell 腳本（`scripts/**/*.sh`）須維持 bash 3.2 相容，禁 `mapfile`/`readarray`/`trap ... RETURN` — `tasks/lessons/20260705-bash-3-2-compat.md` | `scripts/source-lint.sh`（`bash_compat` 檢查段，自身排除） | commit 前 / push 前 / CI | 腳本 |
| 9c | `backend/src/` 內禁止 `IServiceScopeFactory` / `.CreateScope(`，唯 `*Middleware.cs`、`*BackgroundService.cs` 與 `Program.cs` 豁免（Scoped 服務須直接注入依賴，CreateScope 僅限 Singleton Middleware／背景服務避免 captive dependency；背景服務豁免依 `docs/adr/adr-032-outbox-relay-and-event-consumers.md` §4） — `.claude/references/dotnet/di.rule.md` §C + `tasks/lessons/20260403-load-references-before-writing-code.md` | `scripts/source-lint.sh`（`bad_scope` 檢查段） | commit 前 / push 前 / CI | 腳本 |
| 9h | `generated_code = true` 僅允許出現在 Migrations 區段——整檔 analyzer 豁免只限工具產物，手寫檔不得標記 — `tasks/lessons/20260710-generated-code-marker-is-full-analyzer-exemption.md`（已歸檔，防線代記） | `scripts/source-lint.sh`（`bad_generated` 檢查段，掃描全部 tracked `.editorconfig`） | commit 前 / push 前 / CI | 腳本 |
| 9i | 各 `Dockerfile` 的 .NET SDK image 版本須與 `global.json` 相同 — `docs/operations.md`「Image」 | `scripts/source-lint.sh`（`bad_sdk` 檢查段） | commit 前 / push 前 / CI | 腳本 |
| 9j | shell 腳本不得把 `while` 放在管線右側（在 subshell 執行，迴圈內累加的違規數會丟失，防線變成永遠通過） — `tasks/lessons/20260712-pipe-while-subshell-dead-lint.md`（已歸檔，防線代記） | `scripts/source-lint.sh`（`pipe_while` 檢查段） | commit 前 / push 前 / CI | 腳本 |
| **`.feature` 紀律（`CLAUDE.md` §Non-Negotiable + §BDD Scenario Development Cycle，`docs/adr/adr-059-vertical-slices-without-the-kanban.md`）** ||||
| 9g | 動到 `.feature` 內容的 commit 須附 `Spec-change:` trailer 記載核准依據 — `docs/adr/adr-059-vertical-slices-without-the-kanban.md` Implementation Rule 2 | `scripts/git-hooks/commit-msg`（staged diff 的 `.feature` 有增刪行時強制 message 含 `Spec-change: .+`；純改名不觸發；逃生口 `ALLOW_FEATURE_MAINTENANCE=1` 限機械性整理） | commit 前（僅本機 hook；`--no-verify` 可繞過，CI 不覆蓋——誠實標注） | 腳本 |
| 9k | `.feature` 不得有 `@ignore` — `CLAUDE.md` §Non-Negotiable Constraints | `scripts/bdd-lint.sh`（掃描全部 tracked `.feature` 的標籤行） | commit 前 / push 前 / CI | 腳本 |
| **`scripts/adr-lint.sh` — 結構性（1 項，涵蓋 8 個子檢查：Status 格式 / 7 個必要章節 / governance clause / 禁 file:line / 檔名編號連續 / Alternative 需 `Rejected.` / Trade-off 需 `Mitigation:` / `docs/adr/README.md` 索引雙向一致，ADR-028）＋ pre-commit 配套 guard（10a）** ||||
| 10 | `docs/adr/adr-*.md` 結構性合規 — `CLAUDE.md`「Architecture Decision Records (ADR)」段 + 其「Validation」→「Structural lint (mechanical)」子段 | `scripts/adr-lint.sh` | commit 前（僅當 `docs/adr/` 有 staged 變更才觸發，見 `scripts/git-hooks/pre-commit`）/ push 前 / CI | 腳本 |
| 10a | `docs/adr/` 有 staged 變更時，該目錄不得存在 untracked `adr-*.md`（未輪到的 ADR 草稿留 scratchpad；adr-lint 讀工作區，untracked 檔會被 lint 卻不入 commit，遮蔽編號缺口）— `tasks/lessons/20260706-untracked-adr-draft-blocks-commit.md`（已歸檔，防線代記） | `scripts/git-hooks/pre-commit`（`git ls-files --others` 檢查段） | commit 前（僅本機 hook；`--no-verify` 可繞過，CI 不覆蓋——誠實標注） | 腳本 |
| **`dotnet format`** ||||
| 11 | C# 原始碼格式一致性（縮排、`using` 排序等 .NET 預設 whitespace 規則，權威來源仍為工具預設）+ 命名慣例（方法/屬性/型別/事件 PascalCase、私有欄位 `_camelCase`、介面 `I` 前綴、async 方法 `Async` 後綴——`backend/tests` 依 ADR-011 §3 排除 Async 後綴 carve-out）— `docs/adr/adr-011-naming-rules-editorconfig-enforcement.md` + `.claude/references/dotnet/naming.guide.md`（規則細節權威來源） | `backend/.editorconfig`（`dotnet_naming_*` + `dotnet_diagnostic.IDE1006.severity=error`）+ `backend/Directory.Build.props`（`EnforceCodeStyleInBuild=true`）；命名違規在 `dotnet build backend/ApiKeyManagement.slnx` 與 `scripts/ci-checks.sh` `format_check()`（`dotnet format --verify-no-changes`）皆會擋下 | commit 前 / push 前 / CI | 腳本 |
| **`scripts/agent/hook.py` `pre-tool-edit` — Claude Code／Codex 共用寫時攔截，4 個 pattern（`docs/adr/adr-023-cross-harness-hook-and-skill-parity.md`）** ||||
| 12 | 同第 7 項（`new Failure(` 攔截，寫的當下） | `scripts/agent/hook.py` `pre-tool-edit`（`new\s+Failure\s*\(` regex；Claude Edit/Write/MultiEdit 與 Codex apply_patch payload 正規化） | 寫的當下（Claude Code／Codex 原生可攔截 tool path） | 腳本（hook，exit 2 阻擋） |
| 13 | 同第 8 項（bare-string `CreateFailure("..."` 攔截，寫的當下） | `scripts/agent/hook.py` `pre-tool-edit`（`CreateFailure\("` regex） | 寫的當下（Claude Code／Codex 原生可攔截 tool path） | 腳本 |
| 14 | 同第 9 項（`CancellationToken` 命名攔截，寫的當下） | `scripts/agent/hook.py` `pre-tool-edit`（`cancellationToken\|ct` regex） | 寫的當下（Claude Code／Codex 原生可攔截 tool path） | 腳本 |
| 15 | 同第 4 項（`Domain`/`Application`/`*Handler` 注入 `ILogger` 攔截，寫的當下；刻意不攔 `throw`——合法 guard throw 會誤報，見 `tasks/lessons/20260613-pretooluse-hook-high-confidence-only.md`） | `scripts/agent/hook.py` `pre-tool-edit`（`ILogger\s*<` regex，限 `in_logger_zone`） | 寫的當下（Claude Code／Codex 原生可攔截 tool path） | 腳本 |
| **`scripts/agent/hook.py` `post-edit-validate`（ADR-012 P1 行為；ADR-023 跨 harness 共用）** ||||
| 15a | 寫後語法驗證：`.sh`→`bash -n`、`.json`→JSON parse、`.py`→`py_compile`、`.props`/`.csproj`/`.targets`/`.xml`→拒絕 `<!DOCTYPE`/`<!ENTITY` 後以 `xml.etree.ElementTree.parse` 驗 well-formed；直接對應本專案 NU1015 事故（XML 註解 `--` 靜默破壞 `.props`） | `scripts/agent/hook.py` `post-edit-validate`（PostToolUse；Claude 單檔 path，Codex apply_patch 全目標檔） | 寫的當下（Claude Code／Codex 原生可攔截 tool path） | 腳本（hook，exit 2 回饋） |
| **`scripts/machinery-check.sh`（`docs/adr/adr-012-charter-amendments-external-adoption.md`，P2，治理機械本身的自體健檢）** ||||
| 15b | `.claude/settings.json`／`.codex/hooks.json` JSON 合法性、兩 harness 五個 action wiring 完整且只指向可執行／py_compile-clean 的 `scripts/agent/hook.py`、`scripts/**/*.sh` 全數 `bash -n`、`CLAUDE.md`/`AGENTS.md`/`docs/orchestration.md`/`docs/verification-matrix.md` 反引號路徑完整性、每個 tracked `.claude/skills/*/SKILL.md` 皆有正確 `.agents/skills` symlink、每個 tracked `.agents/skills` symlink 的目標存在（fail-loud；pointer 豁免限 `machinery-check:ignore`、glob、gitignored path） | `scripts/machinery-check.sh`（`scripts/ci-checks.sh` fast 與 full 皆呼叫） | commit 前 / push 前 / CI | 腳本 |
| **`scripts/hook-smoke.sh`（`docs/adr/adr-008-learning-loop-injection-and-pending-lessons.md`，與本表同批落地）** ||||
| 16 | `session-context` 注入與跨 harness hooks 必須可測：ADR-008 的新 session／同 session 去重／缺 session fallback + active lesson title/Rule 注入；ADR-023 的 Claude/Codex edit guard、Bash guard、post-edit syntax validation、failure scrubber parity | `scripts/hook-smoke.sh`（`scripts/ci-checks.sh` fast 與 full 皆呼叫，維持「fast ⊂ full」不變式） | commit 前 / push 前 / CI | 腳本 |
| **`scripts/zh-lint.sh`（`docs/adr/adr-009-traditional-chinese-and-zh-lint.md`）** ||||
| 16a | repo 內 tracked 檔案的中文一律正體；簡體字元攔截（OpenCC 字表 vendored + variant 白名單 + `zh-lint:allow` 行內豁免） — `docs/adr/adr-009-traditional-chinese-and-zh-lint.md` | `scripts/zh-lint.sh` + `scripts/data/opencc-STCharacters.txt`（`scripts/ci-checks.sh` fast 與 full 皆呼叫） | commit 前 / push 前 / CI | 腳本 |
| **BDD FunctionalTests（wire contract 鎖定）** ||||
| 17 | `CreateApiKey` 失敗回應必須符合 RFC 9457 Problem Details（`status` / `errorCode` / `title` / `type` / `traceId` + `Content-Type: application/problem+json`），鎖住所有使用此 step 的場景 — `docs/design/api-spec.md` §2.2 | `backend/tests/FunctionalTests/Steps/CreateApiKeySteps.cs` `ThenCreateFailsWithReason` | push 前 / CI（需 Docker／Testcontainers，屬 `ci-checks.sh full` 的 `build_and_test` 段） | 腳本 |
| 18 | `CreateApiKey` 成功回應必須含 `truncatedKey`（`"..." +` 明碼末 4 碼） — `docs/design/api-spec.md` §3.2.1 | `backend/tests/FunctionalTests/Steps/CreateApiKeySteps.cs` `ThenRawKeyIsReturned` | push 前 / CI | 腳本 |
| **API 文件（OpenAPI，`docs/adr/adr-060-openapi-generated-and-verified.md`）** ||||
| 18a | 檔案一致：`docs/api/` 兩份 OpenAPI 與程式產生的結果相同；每個端點恰在其中一份、宣告名稱／摘要／成功回應／錯誤碼，非開發環境不開放 `/openapi/` — ADR-060 Implementation Rules 1、3、5 | `backend/tests/FunctionalTests/Messaging/OpenApiDocumentTests.cs` | push 前 / CI | 腳本 |
| 18b | 行為一致：功能測試中每個回應的狀態碼、錯誤碼、本文欄位（及通過處理的請求本文）符合文件，否則送出請求的測試失敗 — ADR-060 Implementation Rule 4 | `backend/tests/TestInfrastructure/OpenApiContract.cs`（掛在測試主機）；比對邏輯本身由 `backend/tests/FunctionalTests/Messaging/OpenApiMechanismTests.cs` 測 | push 前 / CI | 腳本 |
| 18c | 串接指南 `docs/api/README.md` 提到的操作都在 OpenAPI 內，每段 JSON 範例都符合該操作的請求結構 — ADR-060 Implementation Rule 6 | `backend/tests/FunctionalTests/Messaging/OpenApiGuideTests.cs` | push 前 / CI | 腳本 |
| 18d | 文件可自行查用：兩份 OpenAPI 列出的每個錯誤碼在根層 `x-error-codes` 有原因、下一步與重試分類（沒有多餘的說明）；每個 JSON 請求與成功回應有符合自身結構的範例，`validate-key` 兩種憑證與兩種判定各一，`Problem` 有一個；可為 null 的欄位在 `enum`／`oneOf` 下確實收 null。只檢查存在與結構，說明文字與範例值的語意靠審查 | `backend/tests/FunctionalTests/Messaging/OpenApiReferenceTests.cs` | push 前 / CI | 腳本 |
| 18e | AI 代理人能呼叫的端點與 ADR-062 §2 完全相同，沒有標明開放者一律拒絕（含之後新增的）— ADR-062 Implementation Rules 1、2 | `backend/tests/FunctionalTests/Messaging/AgentAccessTests.cs` | push 前 / CI | 腳本 |
| 18f | 告警規則與儀表板用到的本系統指標，程式裡都有 — `docs/operations.md`「指標」 | `backend/tests/FunctionalTests/Infrastructure/MonitoringFilesTests.cs` | push 前 / CI | 腳本 |
| 18g | `amqps://` 在任何埠都加密，而且只接受信任的 CA 簽發的憑證（套件預設只在 5671 埠加密、不檢查簽發者）— `docs/operations.md`「傳輸加密」 | `backend/tests/FunctionalTests/Infrastructure/BrokerTlsTests.cs` | push 前 / CI | 腳本 |
| 18h | API 因未處理的例外停止時，容器會以非 0 結束，不會停在那裡占滿 CPU | `deploy/backup/drill.sh`（`.github/workflows/restore-drill.yml`） | 每週 / 推上 main 且動到相關檔案 | 腳本 |
| **SharedKernel.Tests** ||||
| 19 | `FailureProvider.CreateFailure()` 是建構 `Failure` 的唯一合法入口：合法 code 忠實回填 `Failure.Code`；`null`／空白／空字串 code 必須丟 `ArgumentException` — `CLAUDE.md` §4「never \`new Failure()\`」的配套單元測試 | `backend/tests/SharedKernel.Tests/Domain/FailureProviderTests.cs`（1 個 `[Fact]` + 1 個 `[Theory]`×5 = 6 個測試案例） | push 前 / CI | 腳本 |
| **`scripts/coverage-check.sh`（`docs/adr/adr-014-handler-coverage-gate.md`）** ||||
| 19a | concrete `*Handler` 類別 coverage ≥ 80%（逐類判定，async state machine 併回母類）— `CLAUDE.md` §4「coverage ≥ 80% per Handler class」+ `docs/adr/adr-014-handler-coverage-gate.md` | `scripts/coverage-check.sh`（本機由 `scripts/ci-checks.sh` full 呼叫；CI 由 `coverage` 工作合併各組測試的報表後呼叫） | push 前 / CI | 腳本 |
| **NuGet audit（`backend/Directory.Build.props` `WarningsAsErrors`）** ||||
| 19b | NuGet 套件（含 transitive）High/Critical 弱點警告（NU1903/NU1904）升為 build error，不再只靠人／AI 盯 warning 輸出 — `CLAUDE.md` §Core Principles「Security First」+ `docs/adr/adr-015-dependency-vulnerability-audit-gate.md` | `backend/Directory.Build.props`（`WarningsAsErrors` 含 `NU1903;NU1904`） | 每次 restore/build（fast 的 format 段、full 的 build 段、CI 共用同一 build） | 腳本 |
| 19h | NuGet 鎖定檔：間接相依固定版本與內容雜湊，專案與 `packages.lock.json` 對不上就失敗、不改寫（改套件後 `dotnet restore backend/ApiKeyManagement.slnx --force-evaluate`） — `docs/adr/adr-015-dependency-vulnerability-audit-gate.md` | `backend/Directory.Build.props`（`RestorePackagesWithLockFile`）；`scripts/ci-checks.sh` `restore_audited`（`--locked-mode`）；`backend/Dockerfile`（`RestoreLockedMode`）；`.github/workflows/security-scan.yml` | gate / image 建置 / CI / 每週掃描與升版 PR | 腳本 |
| 19i | 源碼的資安弱點（C#、TypeScript、workflow） — `docs/adr/adr-049-security-scanning-and-parallel-ci.md` | CodeQL（`.github/workflows/code-scanning.yml`、`.github/codeql.yml`） | 推上 `main` / PR / 每週；結果列在 Security 頁。PR 新增高風險問題時顯示失敗的檢查，但不阻擋合併 | 腳本＋每週人工檢視（SOP-12） |
| 19j | Kubernetes 設定、正式用 Dockerfile 與 GitHub Actions 的不安全設定 — `docs/adr/adr-049-security-scanning-and-parallel-ci.md` | `scripts/deploy-scan.sh`（Trivy，例外在 `deploy/k8s/.trivyignore.yaml`；`scripts/configmap-secrets.py` 檢查機密沒有寫進 ConfigMap，也沒有開啟會接受公開開發機密的模式）；zizmor（`.github/workflows/code-scanning.yml`） | CI / PR / 每週 | 腳本 |
| 19k | 只改文件時略過建置、測試與源碼掃描；四份略過清單必須相同，靜態檢查永遠執行 — `docs/adr/adr-054-documents-skip-build-and-tests.md` | `scripts/docs-only.sh --check`；清單在 `.github/workflows/ci.yml` 與 `code-scanning.yml` | commit 前 / push 前 / CI | 腳本 |
| **Roslyn analyzer gate（`docs/adr/adr-016-roslyn-analyzer-gate.md`）** ||||
| 19c | 語意層品質規則（`CancellationToken` 傳播經 CA2016 直接命中、`throw ex;` 經 CA2200 直接命中、文化敏感字串操作經 CA1304/CA1310/CA1311 直接命中）+ AwesomeAssertions 強制（禁 `xunit.Assert.*`）— 協調憲章明文規則 (i) + `docs/adr/adr-016-roslyn-analyzer-gate.md`、`docs/adr/adr-048-assertion-library-awesomeassertions.md` | `backend/Directory.Build.props`（`AnalysisLevel=latest-recommended` + `CodeAnalysisTreatWarningsAsErrors=true`）+ `Microsoft.CodeAnalysis.BannedApiAnalyzers`（測試三專案 `PackageReference` + 共用 `backend/tests/BannedSymbols.txt`）；editorconfig generated_code 豁免僅限 Migrations 工具產物，手寫檔不得標記（2026-07-10 盲區修復，lesson 20260710-generated-code-marker；該限制自身由第 9h 項機械化） | 每次 restore/build（fast 的 format 段、full 的 build 段、CI 共用同一 build） | 腳本 |
| **HMAC 金鑰雜湊（docs/adr/adr-017-key-hash-hmac-and-hotpath-contract.md）** ||||
| 19d | KeyHash = Base64(HMACSHA256(pepper, rawKey)) 確定性／pepper 敏感性／輸出形狀；pepper 缺值或 < 32 bytes 啟動 fail-fast — docs/adr/adr-017-key-hash-hmac-and-hotpath-contract.md Implementation Rules 3/5 | backend/tests/FunctionalTests/Infrastructure/HmacApiKeyHasherTests.cs | push 前 / CI | 腳本 |
| **學習迴圈 triage（`docs/adr/adr-018-failure-triage-and-observations-retirement.md`）** ||||
| 19e | phase 收尾更新 `tasks/checkpoint.md` 前必跑 failure triage；`REPEAT` 簽名三選一處置（lesson / todo / checkpoint 記不轉理由）— `docs/adr/adr-018-failure-triage-and-observations-retirement.md` 決策 §3。報表末行同時機械判定 lessons triage 門檻（`tasks/lessons/` active ≥ 20 → 到期，`tasks/todo.md` 常設觸發條款的機械前哨；2026-07-10 巡檢根因補訊號，同日 D4 裁決門檻 15→20） | `scripts/failure-triage.sh`（報表，含 `report_lessons_count` 段）＋人工判讀 | phase 收尾 | 人／Orchestrator |
| 19f | validate-key 熱路徑 P99 < 50ms 且 ≥ 100 RPS（成功與失敗路徑） — `CLAUDE.md` §4「Performance (hotpath changes only)」+ `docs/adr/adr-017-key-hash-hmac-and-hotpath-contract.md` Implementation Rule 6(c) | `backend/tests/FunctionalTests/Performance/ValidateKeySmokeTests.cs`（trait `Category=Performance`，未設 `PERF_SMOKE=1` 一律略過；指令見 `README.md`「效能 smoke」）。2026-12-23 量測三次（macOS Arm64 16 CPU、.NET 10.0.5 Release、PostgreSQL／Redis／RabbitMQ 皆為本機容器、10 併發）：成功路徑 P99 7.9–9.9 ms、≥ 4,400 RPS；未知金鑰 P99 ≤ 3.8 ms；scope 不足 P99 ≤ 6.0 ms。負載與壓力測試另用 `perf/run.sh`，方法與 2026-12-24 的結果見 `docs/performance.md` ；CI 以 `.github/workflows/perf.yml` 擋每請求成本變高與明顯變慢（`docs/adr/adr-050-performance-gate-in-ci.md`） | smoke 與容量量測：熱路徑變更時手動執行；每請求成本與短負載：CI / PR（後端、套件或 `perf/` 有改動時） | 人／腳本 |
| 19g | 管理介面（`frontend/`）的 lint、型別檢查、單元與 e2e 測試、build — `docs/adr/adr-034-admin-console-and-deployment.md` | CI 獨立 job `frontend`（`.github/workflows/ci.yml`）；不併入後端 gate | push 後（CI） | 腳本 |
| **AI review 類** ||||
| 20 | Code review：bug 偵測、安全性稽核、依賴影響分析 | `.claude/skills/code-review/SKILL.md`（PR mode / Self mode） | review 時 | Reviewer |
| 21 | Orchestrator review executor 產出：事實覆核（不接受概括摘要）、誠實申報覆核 — `docs/orchestration.md` §2 Executor Contract 第 3 條「誠實申報 blocker」的覆核方；第 5 條 unverified_success 條款（`docs/adr/adr-012-charter-amendments-external-adoption.md` 決策 (a)）明文化「協調者親自執行確定性檢查才能升級為已驗證」 | 無獨立腳本檔——純人工/Orchestrator 執行的 review 步驟，權威來源見 `docs/orchestration.md` §2 與 `tasks/lessons/` 對應條目（簡體字掃描已由第 16a 項機械化，不再屬 review 責任） | review 時 | Orchestrator |
| **人工類** ||||
| 22 | ADR PR review checklist（7 項 judgment 檢查：Context 並排引用 / Decision 邊界 / code 範例 / Rationale 三問 / ≥3 Alternatives / Implementation Rules 可打勾 / 同步項目同 commit） — `docs/adr/_template.md` Review Checklist 註解區（ADR-013 決策 (d) 由 CLAUDE.md 遷移） | 無腳本；本體見 `docs/adr/_template.md` Review Checklist 註解區（ADR-013 決策 (d) 遷移） | review 時 | 人 |
| **`scripts/agent/hook.py` `pre-tool-bash` — Claude Code／Codex 共用 Bash 指令寫時攔截，3 個 pattern** ||||
| 23 | heredoc（`<<`／`<<-`，排除 herestring `<<<`）攔截——heredoc 寫檔曾致本 harness 背景卡死 3.5 小時，見 `tasks/lessons/20260705-heredoc-write-tool.md` | `scripts/agent/hook.py` `pre-tool-bash`（`_HEREDOC` regex） | 寫的當下（Claude Code／Codex Bash hook） | 腳本（hook，exit 2 阻擋） |
| 23a | zsh 對裸 `=` 開頭參數（`=word` 展開）攔截——對應 `(eval):N: == not found` 事故，見 `tasks/lessons/20260705-zsh-bare-equals-expansion.md` | `scripts/agent/hook.py` `pre-tool-bash`（`_ZSH_EQUALS_TOKEN` regex） | 寫的當下（Claude Code／Codex Bash hook） | 腳本 |
| 23b | tool failure observation 必須先做 key-based＋value-based secret scrubbing 再寫入 `.claude/failures.jsonl`，供 ADR-018 phase-close triage 使用 | `scripts/agent/hook.py` `observe-tool-failure`；Claude Code 由 `PostToolUseFailure` 送任意 tool failure，Codex 由 `PostToolUse` 在 response 明確含失敗旗標／非零 exit code 時送入 | tool failure 後（coverage 依 harness event 能力） | 腳本 |
| 23c | zsh 唯讀變數 `status=` 賦值（含 `export`／`local`／`typeset`／`readonly` 前綴、命令位置）攔截——對應 `read-only variable: status` 事故 REPEAT ×2（2026-07-10 兩起並立、2026-07-12 failure-triage 再現），見 `tasks/lessons/20260710-zsh-status-readonly-and-restore-trap.md` | `scripts/agent/hook.py` `pre-tool-bash`（`_ZSH_STATUS_ASSIGN` regex） | 寫的當下（Claude Code／Codex Bash hook） | 腳本（hook，exit 2 阻擋） |

不列 Tessl（`tasks/archive/process-improvement-plan.md` §9.3 D-2 裁決：擱置，不入制度；追蹤項見 `tasks/todo.md` 觸發制擱置項段）。

**第一層 coverage 邊界**：Codex 的 PreToolUse／PostToolUse 只攔其原生支援的 shell、`apply_patch` 與 MCP 等 tool path，且沒有 Claude Code `PostToolUseFailure` 的完整等價事件；第 12–15a、23–23b 項是提早回饋層，不是完整 enforcement boundary。規則完整性仍由 commit／push／CI gates 承擔（ADR-023 Decision §5／§7）。

---

## 無防線區塊（規則存在但查無機械化檢驗，⚠️）

以下規則在 `CLAUDE.md` / ADR 中明文存在，但實查 `scripts/`、`scripts/agent/hook.py`、`backend/tests/Architecture.Tests/` 後找不到對應機械化檢驗；照實標注，不假裝有防線。

| 規則 | 權威來源 | 追蹤狀態 |
|---|---|---|
| ~~Unit test coverage ≥ 80%（Handler code）~~ | ~~`CLAUDE.md` §4 Verification Standards 條列「coverage ≥ 80%」~~ | ✅ **2026-07-05 已機械化** — 規則落點 `docs/adr/adr-014-handler-coverage-gate.md`，防線見主表第 19a 項（`scripts/coverage-check.sh`，`scripts/ci-checks.sh` full 呼叫）；自本區塊移出 |
| 每個 Guard condition 須同時有正向與負向情境 | `CLAUDE.md` §4 Verification Standards 條列「each Guard has positive AND negative scenarios」 | 未追蹤——**2026-07-05 使用者裁決不機械化**（`.feature` 正負配對比對腳本成本高於效益；由 BDD 撰寫紀律 + AI review（主表第 20 項）承擔），比照 `.Value` 條先例 |
| `NEVER` 存取 `.Value` 前未先檢查 `.IsFailure` | `CLAUDE.md` §4 Verification Standards 條列「Error handling / code quality」 | 未追蹤——需資料流/Roslyn analyzer 才可靜態偵測，`backend/tests/Architecture.Tests/` 未見對應測試；**ADR-016 §4 裁決不機械化**——自寫 dataflow analyzer 成本高於現階段效益，由 AI review（第 20 項）+ BDD 行為驗證承擔 |
| `NEVER` 使用空 catch block | `CLAUDE.md` §4 Verification Standards 條列「Error handling / code quality」 | 未追蹤——內建 CA 無對應規則；ADR-016 §4 裁決不為單一規則引入 Sonar 全家桶，維持無防線 |
| ~~`NEVER` 用 `throw ex;`（須 `throw;`）~~ | ~~`CLAUDE.md` §4 Verification Standards 條列「Error handling / code quality」~~ | ✅ **2026-07-05 已機械化** — 經 `docs/adr/adr-016-roslyn-analyzer-gate.md` 由 CA2200 直接命中（防線見主表第 19c 項）；自本區塊移出 |
| ~~`CancellationToken cancel` 須傳播到每個 I/O 呼叫（EF Core / HTTP client / message bus）~~ | ~~`CLAUDE.md` §4 條列「\`CancellationToken cancel\` propagated to every I/O call」~~ | ✅ **2026-07-05 已機械化** — 經 `docs/adr/adr-016-roslyn-analyzer-gate.md` 由 CA2016 直接命中（防線見主表第 19c 項），現況零命中屬防患型（違規第一次出現時即攔）；自本區塊移出 |
| ~~命名慣例：一般 PascalCase 方法 / `_camelCase` 欄位 / `Async` 後綴~~ | ~~`.claude/references/dotnet/naming.guide.md` §B（原 `CLAUDE.md` §4 命名條文已由 ADR-013 瘦身移除，現行 §4 無對應措辭）~~ | ✅ **2026-07-04 已機械化** — 規則落點 `docs/adr/adr-011-naming-rules-editorconfig-enforcement.md`，防線見主表第 11 項（`backend/.editorconfig` `dotnet_naming_*` + `EnforceCodeStyleInBuild`，`dotnet build` 與 `dotnet format --verify-no-changes` 皆會擋下）；`backend/tests` 排除 Async 後綴為 ADR-011 §3 明文 carve-out（BDD step 語意衝突），非機械化缺口；自本區塊移出 |
| ~~FluentAssertions 用於測試斷言，禁止直接比較（如 `Assert.Equal`）~~ | ~~`CLAUDE.md` §4 條列「FluentAssertions in tests」~~ | ✅ **2026-07-05 已機械化** — 經 `docs/adr/adr-016-roslyn-analyzer-gate.md` `Microsoft.CodeAnalysis.BannedApiAnalyzers` 禁 `T:Xunit.Assert`（防線見主表第 19c 項）；自本區塊移出 |
| ~~API Key validation latency P99 < 50ms~~ | ~~`CLAUDE.md` §4「Performance (hotpath changes only)」~~ | ✅ **已追蹤（手動量測，不擋 CI）** — 防線見主表第 19f 項；自本區塊移出 |
| ~~Validation throughput ≥ 100 RPS~~ | ~~`CLAUDE.md` §4「Performance (hotpath changes only)」~~ | ✅ **已追蹤（手動量測，不擋 CI）** — 防線見主表第 19f 項；自本區塊移出 |
| ~~禁止簡體字（正體中文文件）~~ | ~~全域層級規則，repo 內無明文、無 lint~~ | ✅ **2026-07-04 已機械化** — 規則落點 `docs/adr/adr-009-traditional-chinese-and-zh-lint.md`，防線見主表第 16a 項；自本區塊移出 |
| Refactor 紀律：production-only / test-only 不混改（介面/DTO 改名與 wire-contract 變更豁免） | `CLAUDE.md` §BDD「Refactor discipline」段 | 未追蹤——**2026-07-05 使用者裁決不機械化**（合法例外多，staged 路徑比對必然誤報；由 review 承擔） |
| 場景文字須先經使用者核准；重構判斷寫在 PR 說明 | `docs/adr/adr-059-vertical-slices-without-the-kanban.md` Decision §4、Implementation Rule 3 | 本質不可機械化（無法從 diff 判定「誰」核准）；由 PR 審查承擔，核准依據記於 `Spec-change:`（主表 9g） |
| 驗證矩陣同步義務（機制異動同 commit 登記本表） | 本檔治理聲明「同步義務」段 | 半防線——`scripts/machinery-check.sh` 驗「本表引用的路徑存在」，不驗反向「新機制已登記」；缺口明文承認，靠 ADR 同步項目清單與 review 承擔 |
| phase 收尾清掃：已結案項自活帳面（`tasks/todo.md` 為主）移至 `tasks/archive/` | `docs/adr/adr-028-knowledge-ledger-lifecycle-and-adr-index.md` 決策 §2 | 未機械化——「已結案」判定屬語意判斷，**ADR-028 明文裁決不機械化**（字樣比對必然誤報，比照 Refactor 紀律先例）；由 `tasks/checkpoint.md`「如何接上」儀式句（與 failure-triage 同時機）＋review 承擔，archive 檔日期戳可稽核 |

---

## 審校紀錄（2026-07-04 orchestrator review）

- Executor 自查時回報的 4 項並行時序落差（hook-smoke 未接線、`pending-lessons.jsonl` 未刪、`.gitignore` 缺 `.claude/*.marker`、第 16 項為預寫狀態），於本表 commit 時**已全部消解**：Phase B 落地 + orchestrator 裁決 `hook_smoke` 同時接入 fast 與 full（維持「fast ⊂ full」不變式）。
- **仍開放**：`dotnet format` 的權威來源模糊（主表第 11 項）——`backend/.editorconfig` 存在，僅含 2 檔 `generated_code` whitespace 豁免，style/naming 規則未定義，格式規則對應不到任何 `CLAUDE.md`/ADR 條文，權威來源仍為工具預設。裁決狀態維持待規格擁有者決定，追蹤於 `tasks/archive/process-improvement-plan.md` §8.3。（本節為 2026-07-04 當時審校紀錄；此項同日稍後已由 ADR-011／Phase F 關閉，見無防線區塊「命名慣例」列的移出註記。）
- 主表其餘各行「機制」檔案路徑已由 executor 逐一 `ls`/`grep` 確認存在（見下方核對清單），orchestrator 抽驗無誤。

---

## 自查核對清單（機制檔案路徑存在性）

```
OK   backend/tests/Architecture.Tests/BoundedContextIsolationTests.cs
OK   backend/tests/Architecture.Tests/FailureShapeTests.cs
OK   backend/tests/Architecture.Tests/HandlerResultReturnTests.cs
OK   backend/tests/Architecture.Tests/LoggerBoundaryTests.cs
OK   backend/tests/Architecture.Tests/NamingConventionTests.cs
OK   backend/tests/Architecture.Tests/RepositoryReturnTypeTests.cs
OK   scripts/source-lint.sh
OK   scripts/adr-lint.sh
OK   scripts/ci-checks.sh
OK   scripts/agent/hook.py
OK   .codex/hooks.json
OK   .agents/skills/lesson
OK   backend/tests/FunctionalTests/Steps/CreateApiKeySteps.cs
OK   backend/tests/SharedKernel.Tests/Domain/FailureProviderTests.cs
OK   .claude/skills/code-review/SKILL.md
OK   docs/orchestration.md
OK   docs/adr/adr-007-process-governance.md
OK   docs/adr/adr-008-learning-loop-injection-and-pending-lessons.md
OK   docs/design/api-spec.md
OK   CLAUDE.md
OK   AGENTS.md
OK   scripts/git-hooks/pre-commit
OK   scripts/git-hooks/pre-push
OK   scripts/git-hooks/commit-msg
OK   .github/workflows/ci.yml
OK   scripts/hook-smoke.sh   (已接入 ci-checks.sh fast + full——見審校紀錄)
```
