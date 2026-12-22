# 場景來源：docs/bdd/tenant-management.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 管理 Consumer

  # === C4: RegisterConsumer ===

  @ignore
  Scenario: 成功註冊 Consumer
    Given 租戶 "tenant-A" status 為 Active
    And   "tenant-A" 內沒有名為 "order-service" 的 Consumer
    When  Tenant Admin 在 "tenant-A" 註冊 Consumer，name "order-service", description "訂單服務"
    Then  Consumer 建立成功，歸屬 "tenant-A"

  @ignore
  Scenario: 租戶已暫停 — 拒絕註冊
    Given 租戶 "tenant-A" status 為 Suspended
    When  Tenant Admin 嘗試在 "tenant-A" 註冊 Consumer
    Then  註冊失敗，錯誤原因為「租戶已暫停，無法新增 Consumer」

  @ignore
  Scenario: Consumer 名稱在同一 Tenant 內重複 — 拒絕註冊
    Given 租戶 "tenant-A" 內已有名為 "order-service" 的 Consumer
    When  Tenant Admin 在 "tenant-A" 註冊名為 "order-service" 的 Consumer
    Then  註冊失敗，錯誤原因為「Consumer 名稱在此租戶內已存在」

  # === C5: UpdateConsumer ===

  @ignore
  Scenario: 成功更新 Consumer
    Given Consumer "consumer-1" 存在且屬於 "tenant-A"
    When  Tenant Admin 更新 "consumer-1" 的 description 為「訂單服務 v2」
    Then  "consumer-1" 的 description 更新為「訂單服務 v2」

  @ignore
  Scenario: Consumer 不存在 — 拒絕更新
    Given Consumer "consumer-X" 不存在
    When  Tenant Admin 嘗試更新 "consumer-X"
    Then  更新失敗，錯誤原因為「Consumer 不存在」

  @ignore
  Scenario: Consumer 不屬於該 Tenant — 拒絕更新
    Given Consumer "consumer-1" 屬於 "tenant-A"
    When  Tenant Admin 以 "tenant-B" 身份嘗試更新 "consumer-1"
    Then  更新失敗，錯誤原因為「Consumer 不屬於該租戶」

  @ignore
  Scenario: 更新名稱與同 Tenant 下其他 Consumer 重複 — 拒絕更新
    Given "tenant-A" 內已有 Consumer "order-service" 和 "payment-service"
    When  Tenant Admin 將 "payment-service" 的 name 更新為 "order-service"
    Then  更新失敗，錯誤原因為「Consumer 名稱在此租戶內已存在」
