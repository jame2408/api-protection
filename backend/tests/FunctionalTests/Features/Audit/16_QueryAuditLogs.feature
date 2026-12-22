# 場景來源：docs/bdd/audit-compliance.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 審計記錄查詢

  # --- SearchAuditLogs ---

  @ignore
  Scenario: 按租戶查詢審計記錄 — 租戶隔離
    Given "tenant-A" 有 50 筆審計記錄，"tenant-B" 有 30 筆
    When  查詢 "tenant-A" 的審計記錄
    Then  只回傳 "tenant-A" 的記錄，不包含 "tenant-B" 的資料

  @ignore
  Scenario: 多條件篩選
    Given "tenant-A" 有多筆審計記錄
    When  查詢 "tenant-A" 的記錄，篩選 action = KEY_REVOKED, timeFrom = 7 天前, resourceType = "ApiKey"
    Then  只回傳符合所有條件的記錄

  @ignore
  Scenario: Cursor 分頁
    Given "tenant-A" 有 150 筆審計記錄
    When  查詢 "tenant-A" 的記錄，pageSize 為 50
    Then  回傳前 50 筆記錄和 nextCursor
    When  使用 nextCursor 查詢下一頁
    Then  回傳第 51-100 筆記錄和下一個 nextCursor

  # --- ExportAuditLogs ---

  @ignore
  Scenario: 匯出審計記錄
    Given "tenant-A" 有過去 30 天的審計記錄
    When  要求匯出 "tenant-A" 過去 30 天的記錄，format 為 CSV
    Then  系統建立非同步匯出任務，回傳任務 ID
    And   完成後通知下載

  # --- Guard 反向 ---

  @ignore
  Scenario: pageSize 超過上限 — 拒絕查詢
    When  查詢審計記錄，pageSize 為 200（超過上限 100）
    Then  查詢失敗，錯誤原因為「pageSize 不可超過 100」
