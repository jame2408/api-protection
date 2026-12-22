# 場景來源：docs/bdd/tenant-management.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 管理租戶

  # === C1: CreateTenant ===

  @ignore
  Scenario: 成功建立租戶
    Given 沒有名為 "Acme Corp" 的租戶
    When  Platform Admin 建立租戶，name 為 "Acme Corp"
    Then  租戶建立成功，status 為 Active

  @ignore
  Scenario: 租戶名稱為空 — 拒絕建立
    When  Platform Admin 建立租戶，name 為空
    Then  建立失敗，錯誤原因為「租戶名稱不可為空」

  @ignore
  Scenario: 租戶名稱重複 — 拒絕建立
    Given 已存在名為 "Acme Corp" 的租戶
    When  Platform Admin 建立名為 "Acme Corp" 的租戶
    Then  建立失敗，錯誤原因為「租戶名稱已存在」

  # === C2: SuspendTenant ===

  @ignore
  Scenario: 暫停租戶
    Given 租戶 "tenant-A" status 為 Active
    When  Platform Admin 暫停 "tenant-A"，reason 為「違反使用條款」
    Then  "tenant-A" 的 status 變為 Suspended

  @ignore
  Scenario: 租戶非 Active — 拒絕暫停
    Given 租戶 "tenant-A" status 為 Suspended
    When  Platform Admin 暫停 "tenant-A"
    Then  暫停失敗，錯誤原因為「租戶狀態非 Active」

  # === C3: ReactivateTenant ===

  @ignore
  Scenario: 重新啟用租戶
    Given 租戶 "tenant-A" status 為 Suspended
    When  Platform Admin 重新啟用 "tenant-A"
    Then  "tenant-A" 的 status 變為 Active

  @ignore
  Scenario: 租戶非 Suspended — 拒絕重新啟用
    Given 租戶 "tenant-A" status 為 Active
    When  Platform Admin 重新啟用 "tenant-A"
    Then  操作失敗，錯誤原因為「租戶狀態非 Suspended」

  @ignore
  Scenario: 租戶不存在 — 拒絕操作
    Given 租戶 "tenant-X" 不存在
    When  Platform Admin 嘗試暫停 "tenant-X"
    Then  操作失敗，錯誤原因為「租戶不存在」
