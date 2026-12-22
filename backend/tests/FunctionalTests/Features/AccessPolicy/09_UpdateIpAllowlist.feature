# 場景來源：docs/bdd/access-policy.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 更新 IP 白名單

  # --- Guard 全部通過 ---

  @ignore
  Scenario: 成功設定 IP 白名單
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   "key-A" 狀態為 Active（非終態）
    When  Consumer 將 "key-A" 的 IP 白名單更新為 ["192.168.1.0/24", "10.0.0.0/8"]
    Then  AccessPolicy 的 ipAllowlist 更新為 ["192.168.1.0/24", "10.0.0.0/8"]
    And   系統產生 PolicyUpdated 事件，changedFields 包含 "ipAllowlist"，含 before 和 after

  @ignore
  Scenario: 清空白名單 — 回到預設開放
    Given 金鑰 "key-A" 的 AccessPolicy 存在，ipAllowlist 為 ["192.168.1.0/24"]
    And   "key-A" 狀態為 Active
    When  Consumer 將 "key-A" 的 IP 白名單更新為空集合
    Then  AccessPolicy 的 ipAllowlist 更新為空集合（不限制 IP）
    And   系統產生 PolicyUpdated 事件

  # --- 逐 Guard 反向 ---

  @ignore
  Scenario: Policy 不存在 — 拒絕更新
    Given 金鑰 "key-X" 沒有關聯的 AccessPolicy
    When  Consumer 嘗試更新 "key-X" 的 IP 白名單
    Then  更新失敗，錯誤原因為「Policy 不存在」

  @ignore
  Scenario: 關聯金鑰已在終態 — 拒絕更新
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   "key-A" 狀態為 Expired
    When  Consumer 嘗試更新 "key-A" 的 IP 白名單
    Then  更新失敗，錯誤原因為「金鑰已在終態，無法修改 Policy」

  @ignore
  Scenario: CIDR 格式不合法 — 拒絕更新
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   "key-A" 狀態為 Active
    When  Consumer 將 IP 白名單更新為 ["not-a-cidr"]
    Then  更新失敗，錯誤原因為「CIDR 格式不合法」

  @ignore
  Scenario: 包含 0.0.0.0/0 全開白名單 — 拒絕更新
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   "key-A" 狀態為 Active
    When  Consumer 將 IP 白名單更新為 ["192.168.1.0/24", "0.0.0.0/0"]
    Then  更新失敗，錯誤原因為「禁止使用 0.0.0.0/0，如需不限制請使用空集合」
