# 場景來源：docs/bdd/tenant-management.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 驗證 Consumer 身份（I1 查詢）

  @ignore
  Scenario: 驗證通過 — 租戶 Active 且 Consumer 存在
    Given 租戶 "tenant-A" status 為 Active
    And   Consumer "consumer-1" 屬於 "tenant-A"
    When  Key Lifecycle 查詢 ValidateConsumer(tenantId: "tenant-A", consumerId: "consumer-1")
    Then  回傳 valid = true, tenantStatus = Active

  @ignore
  Scenario: 租戶不存在 — 驗證失敗
    Given 租戶 "tenant-X" 不存在
    When  Key Lifecycle 查詢 ValidateConsumer(tenantId: "tenant-X", consumerId: "consumer-1")
    Then  回傳錯誤 TENANT_NOT_FOUND

  @ignore
  Scenario: 租戶已暫停 — 驗證失敗
    Given 租戶 "tenant-A" status 為 Suspended
    When  Key Lifecycle 查詢 ValidateConsumer(tenantId: "tenant-A", consumerId: "consumer-1")
    Then  回傳錯誤 TENANT_SUSPENDED

  @ignore
  Scenario: Consumer 不存在 — 驗證失敗
    Given 租戶 "tenant-A" status 為 Active
    And   Consumer "consumer-X" 不屬於 "tenant-A"
    When  Key Lifecycle 查詢 ValidateConsumer(tenantId: "tenant-A", consumerId: "consumer-X")
    Then  回傳錯誤 CONSUMER_NOT_FOUND
