# 場景來源：docs/bdd/monitoring-detection.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 管理安全警報

  # === C4: AcknowledgeAlert ===

  @ignore
  Scenario: 確認 Alert（Open → Acknowledged）
    Given SecurityAlert "alert-1" 狀態為 Open
    When  Security Admin 確認 "alert-1"
    Then  "alert-1" 狀態變為 Acknowledged

  # === C5: ResolveAlert ===

  @ignore
  Scenario: 從 Open 直接解決 Alert
    Given SecurityAlert "alert-1" 狀態為 Open
    When  Security Admin 解決 "alert-1"，resolution 為「誤報，該金鑰為內部測試」
    Then  "alert-1" 狀態變為 Resolved

  @ignore
  Scenario: 從 Acknowledged 解決 Alert
    Given SecurityAlert "alert-1" 狀態為 Acknowledged
    When  Security Admin 解決 "alert-1"，resolution 為「已手動撤銷相關金鑰」
    Then  "alert-1" 狀態變為 Resolved

  # --- Guard 反向 ---

  @ignore
  Scenario: Alert 不存在 — 拒絕操作
    Given SecurityAlert "alert-X" 不存在
    When  Security Admin 嘗試確認 "alert-X"
    Then  操作失敗，錯誤原因為「Alert 不存在」

  @ignore
  Scenario: 非 Open 狀態 — 拒絕確認
    Given SecurityAlert "alert-1" 狀態為 Acknowledged
    When  Security Admin 嘗試確認 "alert-1"
    Then  確認失敗，錯誤原因為「只有 Open 狀態的 Alert 可以確認」

  @ignore
  Scenario: 已 Resolved — 拒絕任何操作
    Given SecurityAlert "alert-1" 狀態為 Resolved
    When  Security Admin 嘗試解決 "alert-1"
    Then  操作失敗，錯誤原因為「Alert 已解決，無法再操作」

  @ignore
  Scenario: 未提供 resolution — 拒絕解決
    Given SecurityAlert "alert-1" 狀態為 Open
    When  Security Admin 解決 "alert-1"，resolution 為空
    Then  解決失敗，錯誤原因為「必須提供解決說明」
