# 場景來源：docs/bdd/monitoring-detection.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 管理偵測規則

  # === C1: CreateRule ===

  @ignore
  Scenario: 成功建立偵測規則
    Given 沒有名為 "high-failure-rate" 的偵測規則
    When  Security Admin 建立偵測規則：name "high-failure-rate", metric AUTH_FAILURE_RATE, window 5min, operator GT, threshold 50%, action Lock, cooldown 30min
    Then  規則建立成功，isActive 為 true

  @ignore
  Scenario: 規則名稱為空 — 拒絕建立
    When  Security Admin 建立偵測規則，name 為空
    Then  建立失敗，錯誤原因為「規則名稱不可為空」

  @ignore
  Scenario: 規則名稱重複 — 拒絕建立
    Given 已存在名為 "high-failure-rate" 的偵測規則
    When  Security Admin 建立名為 "high-failure-rate" 的偵測規則
    Then  建立失敗，錯誤原因為「規則名稱已存在」

  @ignore
  Scenario: condition 結構不合法 — 拒絕建立
    When  Security Admin 建立偵測規則，metric 為不支援的類型 "UNKNOWN_METRIC"
    Then  建立失敗，錯誤原因為「condition 結構不合法」

  @ignore
  Scenario: cooldown 為零或負數 — 拒絕建立
    When  Security Admin 建立偵測規則，cooldown 為 0
    Then  建立失敗，錯誤原因為「cooldown 必須大於 0」

  # === C2: UpdateRule ===

  @ignore
  Scenario: 成功更新偵測規則
    Given 偵測規則 "rule-1" 存在，threshold 為 50%
    When  Security Admin 更新 "rule-1" 的 threshold 為 70%
    Then  "rule-1" 的 threshold 更新為 70%

  @ignore
  Scenario: 規則不存在 — 拒絕更新
    Given 偵測規則 "rule-X" 不存在
    When  Security Admin 嘗試更新 "rule-X"
    Then  更新失敗，錯誤原因為「規則不存在」

  @ignore
  Scenario: 未提供任何更新欄位 — 拒絕更新
    Given 偵測規則 "rule-1" 存在
    When  Security Admin 更新 "rule-1"，未提供任何欄位
    Then  更新失敗，錯誤原因為「至少須提供一個更新欄位」

  @ignore
  Scenario: 更新的 condition 不合法 — 拒絕更新
    Given 偵測規則 "rule-1" 存在
    When  Security Admin 更新 "rule-1" 的 window 為 -1min
    Then  更新失敗，錯誤原因為「condition 結構不合法」

  # === C3: ToggleRule ===

  @ignore
  Scenario: 停用偵測規則
    Given 偵測規則 "rule-1" 存在，isActive 為 true
    When  Security Admin 將 "rule-1" 設為停用
    Then  "rule-1" 的 isActive 變為 false

  @ignore
  Scenario: 啟用偵測規則
    Given 偵測規則 "rule-1" 存在，isActive 為 false
    When  Security Admin 將 "rule-1" 設為啟用
    Then  "rule-1" 的 isActive 變為 true

  @ignore
  Scenario: 規則不存在 — 拒絕切換
    Given 偵測規則 "rule-X" 不存在
    When  Security Admin 嘗試切換 "rule-X"
    Then  操作失敗，錯誤原因為「規則不存在」
