# 場景來源：docs/bdd/access-policy.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 更新速率限制

  # --- Guard 全部通過 ---

  @ignore
  Scenario: 成功更新速率限制
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   "key-A" 狀態為 Active（非終態）
    When  Consumer 更新 "key-A" 的速率限制：quotaLimit 10000, quotaPeriod 1hour, rateLimit 100, burstLimit 200
    Then  AccessPolicy 的 rateLimitConfig 更新為指定值
    And   系統產生 PolicyUpdated 事件，changedFields 包含 "rateLimitConfig"，含 before 和 after

  # --- 逐 Guard 反向 ---

  @ignore
  Scenario: Policy 不存在 — 拒絕更新
    Given 金鑰 "key-X" 沒有關聯的 AccessPolicy
    When  Consumer 嘗試更新 "key-X" 的速率限制
    Then  更新失敗，錯誤原因為「Policy 不存在」

  @ignore
  Scenario: 關聯金鑰已在終態 — 拒絕更新
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   "key-A" 狀態為 Revoked
    When  Consumer 嘗試更新 "key-A" 的速率限制
    Then  更新失敗，錯誤原因為「金鑰已在終態，無法修改 Policy」

  @ignore
  Scenario: quotaLimit 為零或負數 — 拒絕更新
    When  Consumer 更新速率限制：quotaLimit 0
    Then  更新失敗，錯誤原因為「quotaLimit 必須大於 0」

  @ignore
  Scenario: rateLimit 為零或負數 — 拒絕更新
    When  Consumer 更新速率限制：rateLimit -1
    Then  更新失敗，錯誤原因為「rateLimit 必須大於 0」

  @ignore
  Scenario: burstLimit 小於 rateLimit — 拒絕更新
    When  Consumer 更新速率限制：rateLimit 100, burstLimit 50
    Then  更新失敗，錯誤原因為「burstLimit 必須大於或等於 rateLimit」

  @ignore
  Scenario: quotaPeriod 不在允許集合 — 拒絕更新
    When  Consumer 更新速率限制：quotaPeriod 5min
    Then  更新失敗，錯誤原因為「quotaPeriod 必須為 1min、1hour、1day 或 1month」
