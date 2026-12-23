# 場景來源：role-management discovery R6／R11／H3；ADR-027 §2–§5；ADR-035 §3、§4
Feature: 授權下的金鑰

  Background:
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
      | orders   | consumer-ord | bob   |
    And   團隊 "payments" 擁有 scope "payments:read"
    And   團隊 "payments" 擁有 scope "payments:write"
    And   團隊 "orders" 擁有 scope "orders:read"
    And   操作者為團隊管理者 "bob"

  @ignore
  Scenario: 在生效授權下建立金鑰 — 成功
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    When  "orders" 以該授權建立金鑰 "key-A"，scope 為 "payments:read"
    Then  金鑰建立成功
    And   金鑰 "key-A" 的詳情 grantId 為該授權

  @ignore
  Scenario: 使用其他團隊的 scope 卻未帶授權 — 拒絕建立
    When  "orders" 建立金鑰 "key-A"，scope 為 "payments:read"，不帶授權
    Then  回應為錯誤 422 SCOPE_NOT_GRANTED

  @ignore
  Scenario: scope 超出授權範圍 — 拒絕建立
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    When  "orders" 以該授權建立金鑰 "key-A"，scope 為 "payments:write"
    Then  回應為錯誤 422 SCOPE_NOT_GRANTED

  @ignore
  Scenario: 授權尚未核准 — 拒絕建立
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Requested
    When  "orders" 以該授權建立金鑰 "key-A"，scope 為 "payments:read"
    Then  回應為錯誤 409 GRANT_NOT_ACTIVE

  @ignore
  Scenario: 引用其他 Consumer 的授權 — 拒絕建立
    Given 租戶 "tenant-A" 另有團隊 "reports"，Consumer 為 "consumer-rep"，管理者為 "erin"
    And   "reports" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    When  "orders" 以該授權建立金鑰 "key-A"，scope 為 "payments:read"
    Then  回應為錯誤 422 GRANT_NOT_FOUND

  @ignore
  Scenario: 使用自己團隊的 scope — 不需要授權
    When  "orders" 建立金鑰 "key-A"，scope 為 "orders:read"，不帶授權
    Then  金鑰建立成功

  @ignore
  Scenario: 輪替授權下的金鑰 — 新金鑰沿用原授權
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    And   "orders" 已以該授權持有金鑰 "key-A"，scope 為 "payments:read"
    When  操作者輪替 "key-A"
    Then  輪替成功
    And   後繼金鑰的 grantId 為該授權

  @ignore
  Scenario: 輪替前 scope 已歸屬其他團隊且無授權 — 拒絕輪替
    Given "orders" 持有無授權的金鑰 "key-A"，scope 為 "payments:read"
    When  操作者輪替 "key-A"
    Then  回應為錯誤 422 SCOPE_NOT_GRANTED

  @ignore
  Scenario: 收回授權 — 其下金鑰一併撤銷
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    And   "orders" 已以該授權持有金鑰 "key-A"，scope 為 "payments:read"
    And   "orders" 已以該授權持有金鑰 "key-B"，scope 為 "payments:read"
    And   金鑰 "key-B" 已被暫停
    And   操作者為 Security Admin
    When  操作者收回該授權，原因為「金鑰外洩」
    Then  授權狀態為 Revoked，裁決原因為「金鑰外洩」
    And   金鑰 "key-A"、"key-B" 皆為 Revoked 且產生 KeyRevoked 事件
    And   以 "key-A" 的完整金鑰呼叫驗證會被拒絕
