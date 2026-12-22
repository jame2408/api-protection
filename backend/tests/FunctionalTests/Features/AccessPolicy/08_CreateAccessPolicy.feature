# 場景來源：docs/bdd/access-policy.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 建立 Access Policy

  # --- Guard 全部通過 ---

  @ignore
  Scenario: 建立金鑰時自動建立預設 Policy
    Given 金鑰 "key-A" 尚未關聯任何 AccessPolicy
    When  系統在 CreateApiKey 交易內為 "key-A" 建立 Policy
    Then  產生新的 AccessPolicy，ipAllowlist 為空集合，rateLimitConfig 為系統預設值
    And   系統產生 PolicyCreated 事件，包含 policyId、keyId、ipAllowlist、rateLimitConfig

  # --- Guard 反向 ---

  @ignore
  Scenario: 金鑰已關聯 Policy — 拒絕重複建立
    Given 金鑰 "key-A" 已關聯一個 AccessPolicy
    When  系統嘗試為 "key-A" 再次建立 Policy
    Then  建立失敗，錯誤原因為「該金鑰已有關聯的 AccessPolicy」
