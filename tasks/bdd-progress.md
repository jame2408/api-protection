# BDD 場景實作進度

> 場景定義與順序以 `tests/FunctionalTests/Features/` 內的 `.feature` 文件為準（目前有 `KeyLifecycle/`、`DataPlane/`、`AccessPolicy/`、`TenantManagement/`、`Audit/` 與 `Monitoring/`、`TeamAccess/` 等子目錄）。
> 未實作場景標記 `@ignore`；`.feature` 文件已用數字前綴排序，字母序 = Wave 順序。**檔內場景順序即實作順序**——`07_ValidateKey.feature` 的 IP 白名單場景刻意置於檔尾（Wave 9），與漏斗層序脫鉤。

---

## 如何找到下一個場景

每次開始作業，依序執行：

```bash
# 1. 找出下一個待實作場景（行號需數值排序：純字典序會把同檔的 13 行排在 5 行前）
grep -rn "@ignore" backend/tests/FunctionalTests/Features/ | sort -t: -k1,1 -k2,2n | head -1

# 2. 確認整體進度
grep -rc "@ignore" backend/tests/FunctionalTests/Features/
```

第一個輸出即為本次目標場景。移除該場景的 `@ignore` tag，進入 Red-Green 循環。

---

## 目前進度

**已通過：** 258 / 260  
**下一個：** `03_SuspendResumeKey.feature`「資安管理員暫停的金鑰，租戶管理員不能恢復」（258 / 260）

> Wave 9 實作順序：`08` → `09` → `10` → `07_ValidateKey.feature` 檔尾的 IP 白名單場景。
> Wave 10（2026-12-23 依使用者委派晉升）實作順序：`11` → `12` → `13`。
> Wave 11（2026-12-23 依使用者委派晉升）實作順序：`14` → `15` → `16`。
> Wave 12（2026-12-23 依使用者委派晉升）實作順序：`17` → `18` → `19` → `20`。
> Wave 13（2026-12-23 依使用者委派晉升，ADR-033）實作順序：`21_Authorization` → `22_Queries`。
> Wave 20（2026-12-23 依使用者委派晉升，ADR-037）實作順序：`28_SignatureKeys` → `29_ValidateSignedRequest`。

---

## Wave 概覽與實作順序

| 文件 | Wave | Feature | 場景數 | 涉及 BC | 特殊需求 |
|------|------|---------|--------|---------|---------|
| `01_CreateApiKey.feature` | 1 | 建立 API 金鑰 | 13 | TenantManagement、KeyLifecycle、AccessPolicy | 整體 stack 首次通 |
| `02_RevokeKey.feature` | 2 | 撤銷金鑰 | 10 | KeyLifecycle.RevokeKey | Rotating 狀態需 seed |
| `03_SuspendResumeKey.feature` | 3 | 暫停與恢復金鑰 | 10 | KeyLifecycle.SuspendKey、ResumeKey | AuthToken 機制（Wave 3 前須建立） |
| `04_LockUnlockKey.feature` | 4 | 鎖定與解鎖金鑰 | 6 | KeyLifecycle.LockKey、UnlockKey | System 角色 |
| `05_RotateKey.feature` | 5+6 | 輪替金鑰 + 完成寬限期 | 9 | KeyLifecycle.RotateKey、CompleteGracePeriodJob | FakeClock（Wave 5 後段） |
| `06_ExpireKey.feature` | 7 | 金鑰到期處理 | 8 | KeyLifecycle.ExpireKeyJob | FakeClock |
| `07_ValidateKey.feature` | 8＋9 | 金鑰驗證（Data Plane） | 13（Wave 8 共 12 條；IP 白名單 1 條屬 Wave 9） | Data Plane（validate-key）、KeyLifecycle 查詢、AccessPolicy | ADR-029 系統側漏斗；`KeyHash` 唯一索引 |
| `08_CreateAccessPolicy.feature` | 9 | 建立 Access Policy | 2 | AccessPolicy、KeyLifecycle | 金鑰與 Policy 同一交易 |
| `09_UpdateIpAllowlist.feature` | 9 | 更新 IP 白名單 | 6 | AccessPolicy、KeyLifecycle 查詢 | `ipAllowlist` migration |
| `10_UpdateRateLimit.feature` | 9 | 更新速率限制 | 7 | AccessPolicy、KeyLifecycle 查詢 | `rateLimitConfig` migration |
| `11_ManageTenant.feature` | 10 | 管理租戶 | 8 | TenantManagement | `Tenants` 欄位與唯一索引 migration、PlatformAdmin token |
| `12_ManageConsumer.feature` | 10 | 管理 Consumer | 7 | TenantManagement | `Consumers` 欄位與複合唯一索引 migration |
| `13_ValidateConsumer.feature` | 10 | 驗證 Consumer 身份 | 4 | TenantManagement（I1） | 實作已存在 |
| `14_WriteAuditEntry.feature` | 11 | 審計記錄寫入 | 6 | Audit（I3／I5／I9） | outbox relay 與消費端（ADR-032）、`AuditEntries` migration |
| `15_AuditImmutability.feature` | 11 | 審計記錄不可變性 | 2 | Audit | WORM trigger |
| `16_QueryAuditLogs.feature` | 11 | 審計記錄查詢 | 5 | Audit | keyset 分頁、匯出背景工作 |
| `17_ManageDetectionRules.feature` | 12 | 管理偵測規則 | 12 | Monitoring | `DetectionRules` migration |
| `18_ManageAlerts.feature` | 12 | 管理安全警報 | 7 | Monitoring | `SecurityAlerts` migration |
| `19_DetectAnomalies.feature` | 12 | 異常偵測與自動防禦 | 7 | Monitoring、KeyLifecycle（I6） | Redis 滑動窗口、`IKeyLockService` |
| `20_UsageBaseline.feature` | 12 | 使用基線管理 | 4 | Monitoring（I4） | outbox 事件消費 |
| `21_Authorization.feature` | 13 | 授權邊界 | 11 | 全部 control-plane BC、SharedWeb | `TenantScopeFilter`、角色 policy（ADR-033） |
| `22_Queries.feature` | 13 | 查詢端點 | 19 | 全部 control-plane BC、SharedWeb | 共用 keyset 分頁、`KeyLastFour` migration |
| `23_AdminConsoleQueries.feature` | 16 | 管理介面查詢端點 | 13 | TenantManagement、KeyLifecycle | 共用 keyset 分頁、租戶隔離（ADR-034 §2） |
| `24_ManageTeams.feature` | 17 | 管理團隊與 scope 歸屬 | 10 | TeamAccess、KeyLifecycle | `Teams` 表、`ScopeRegistry.OwnerTeamId` |
| `25_AccessGrants.feature` | 17 | 跨團隊存取授權 | 13 | TeamAccess | `AccessGrants` 表 |
| `26_GrantedKeys.feature` | 17 | 授權下的金鑰 | 9 | KeyLifecycle、TeamAccess | `ApiKeys.GrantId`、grant advisory lock |
| `27_ManageScopes.feature` | 19 | scope 核可與歸屬變更 | 15 | TeamAccess、KeyLifecycle、Audit | `ScopeRegistry.Status`／`CreatedAt` migration、ADR-035 §6 |

---

## 基礎設施解鎖點

| 時機 | 需要的基礎設施 |
|------|--------------|
| Wave 1 開始前 | EF Core Migration、Respawn 初始化 |
| Wave 3 開始前 | AuthToken 機制（Security Admin / Consumer / System 的 JWT）— **已建立**（ADR-024 Phase 2） |
| Wave 5 寬限期場景前 | FakeClock 實作（`ISystemClock`）並注入 WebApplicationFactory |
| Wave 8 開始前 | `KeyHash` 唯一索引 migration（ADR-017 Rule 6(a)）— 驗證熱路徑以雜湊直接命中，此索引是查找主鍵 |
| Wave 9 開始前 | AccessPolicy 側 `ipAllowlist` 可供驗證路徑讀取（第一刀只查 KeyLifecycle 側欄位） |
