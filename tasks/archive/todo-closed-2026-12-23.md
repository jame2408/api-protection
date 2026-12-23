# Todo 結案項（2026-12-23，ADR-028）

原文與處置並列；編號沿用 `tasks/todo.md`。

## #4

原文：**`VALIDATION_ERROR` prefix matches too loosely** (`CreateApiKeyEndpoint.cs:49`, `CreateApiKeyFailureCodes.cs:11`). Tighten to `"VALIDATION_ERROR:"` so unrelated codes starting with the same letters can't accidentally fall into 400.

處置：已修：只有 `VALIDATION_ERROR` 與 `VALIDATION_ERROR:*` 回 400（`ApiProblemTests`）。

## #14

原文：**`ITenantQueryContext` registration location.** Currently `InfrastructureModule.cs:25`. Per BC-isolation principle the abstraction belongs to TenantManagement; register in `TenantManagementModule` (Infrastructure can expose a small `AddAppDbContext` helper for the BC module to call). Or document the placement.

處置：判定不做：所有 repository／port adapter 一律在 `InfrastructureModule` 註冊（composition root），單搬 `ITenantQueryContext` 反而不一致；抽象本身仍歸 TenantManagement。

## #15

原文：**`ScopeRegistryEntry` record declared inside `AppDbContext.cs:28`.** Should live in `KeyLifecycle/Domain/` (where `IScopeRegistry` lives) so Infrastructure isn't owning a domain record.

處置：已修：`ScopeRegistryEntry` 移至 `KeyLifecycle/Domain/`（資料表不變，無 migration）。

## #16

原文：**`ScopeRegistryService` named as `*Service` but is a Repository** (`Infrastructure/Persistence/Repositories/ScopeRegistryService.cs`). Rename to `ScopeRegistryRepository` for naming consistency with `ApiKeyRepository`, `AccessPolicyRepository`.

處置：已修：改名 `ScopeRegistryRepository`。

## #17

原文：**Anaemic `ApiKey` aggregate.** All invariants (limit, name uniqueness, scope existence, expiry) live in the Handler; `ApiKey.Create` only constructs the entity. At least the intrinsic invariants (`expiresAt > now`, `scopes.Any()`) should move into the aggregate constructor. Cross-aggregate guards (count, name uniqueness) stay in the Handler — they need DB access.

處置：已修（僅內在不變條件）：`ApiKey.RequireScopes`／`RequireValidExpiry`；`Create` 簽章不變（seed 需要能造過期金鑰），跨聚合 guard 留在 Handler。

## #18

原文：**`Result<TValue, TError>` double implicit conversion is a latent footgun.** No call site uses `Result<X, X>` today, but if anyone ever returns `Result<string, string>` the conversion is ambiguous. Consider explicit `Result.Ok(value)` / `Result.Fail(err)` factories or constraining `TError` to `Failure` everywhere.

處置：已修：`Result<TValue, TError>` 限定 `TError : Failure`。

## #21

原文：**`ApiKeyManagementWebApplicationFactory.cs:28-29` uses `Environment.SetEnvironmentVariable(...)`** — process-wide leakage; parallel test classes will see last-write-wins. Switch to `builder.UseSetting(...)` or `ConfigureAppConfiguration`.

處置：已修：改用 `builder.UseSetting`。

## #22

原文：**`TestHooks.cs:103-105` opens a fresh `NpgsqlConnection` per `ResetAsync`** instead of reusing the long-lived checkpoint connection at line 69. Pure overhead.

處置：已修：Respawn 重用單一開啟中的連線。

## #23

原文：**Testcontainers don't use `.WithReuse(true)`** — each local dev iteration pays the full container startup. Add reuse for dev productivity (CI behaviour unchanged).

處置：判定不做：reuse 會讓容器內狀態跨執行殘留（migration 就地修訂後舊 schema 仍在、RabbitMQ 佇列、並行 worktree 共用同一容器），測試結果不再可重現；現行整套約 25 秒，省下的啟動時間不值得。

## #24

原文：**No test data builders in `TestInfrastructure/`.** As more BCs come online each step file will repeat seed code. Add a `TenantBuilder` / `ApiKeyBuilder` etc. before the next BDD wave.

處置：判定不做：`ApiKeySeeding`／`TenantSeeding` 共用 seed helper 已涵蓋重複需求，另建 builder 型別只是換寫法。

## #25

原文：~~**No auth on `CreateApiKeyEndpoint`**~~ — **結案（ADR-024 Phase 2）**：JwtBearer 認證＋`RequireAuthorization()` 已同步套用至全部 control-plane endpoints（`CreateApiKeyEndpoint`、`RevokeKeyEndpoint`）；`RevokeLeakedKeysEndpoint`（內部端點）明文 `AllowAnonymous()`＋債務註解。IDOR（URL tenantId ↔ claims 交叉驗證）與角色授權（403）仍後置，見 ADR-024 易混淆概念表。

處置：結案：IDOR 交叉驗證與角色授權已由 ADR-033 兌現（`TenantScopeFilter`、各端點角色 policy、`21_Authorization.feature`、`EndpointAuthorizationTests`）。

## 協調者補結（2026-12-23）

- **#7 Active 金鑰上限的並行競態** — 已完成（`8e17da0`）：建立流程以交易級 advisory lock 序列化，名稱由部分唯一索引保證；並行測試見 `backend/tests/FunctionalTests/Messaging/ConcurrencyTests.cs`。
- **#8 恆定時間比較** — 已完成（`4126fd4`）：`ValidateKeyHandler` 使用 `CryptographicOperations.FixedTimeEquals`。
- **#26 請求長度與字元檢查** — 已完成（Wave 13–14）：由 Handler／Domain guard 承擔，不引入 FluentValidation；上限數值見 `docs/design/api-spec.md`。
- **#27 Audit／Monitoring 空殼** — 已完成（Wave 11、12）。
- **#28 step definitions** — 已完成：`.feature` 無 `@ignore`。
