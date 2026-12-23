# 場景來源：role-management discovery R8／R10／H4；ADR-035 §1、§3；docs/detailed-design/team-access.md §1
Feature: 管理團隊與 scope 歸屬

  Scenario: TenantAdmin 註冊團隊 — 成功
    Given 租戶 "tenant-A" 有尚未屬於任何團隊的 Consumer "consumer-pay"
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者註冊團隊 "payments"，Consumer 為 "consumer-pay"，管理者為 "alice"
    Then  團隊 "payments" 建立成功，管理者為 "alice"
    And   團隊 "payments" 產生 TeamRegistered 事件

  Scenario: Consumer 已屬於其他團隊 — 拒絕註冊
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者註冊團隊 "billing"，Consumer 為 "consumer-pay"，管理者為 "carol"
    Then  回應為錯誤 409 TEAM_CONSUMER_ALREADY_LINKED

  Scenario: 管理者名單為空 — 拒絕註冊
    Given 租戶 "tenant-A" 有尚未屬於任何團隊的 Consumer "consumer-pay"
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者註冊團隊 "payments"，Consumer 為 "consumer-pay"，不指定管理者
    Then  回應為錯誤 400 VALIDATION_ERROR:admins_empty

  Scenario: TenantAdmin 更新團隊管理者 — 成功
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者將團隊 "payments" 的管理者改為 "dave"
    Then  團隊 "payments" 的管理者為 "dave"
    And   團隊 "payments" 產生 TeamAdminsChanged 事件

  Scenario: 團隊管理者註冊自己團隊的 scope — 成功
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
    And   操作者為團隊管理者 "alice"
    When  操作者為團隊 "payments" 註冊 scope "payments:read"
    Then  scope "payments:read" 屬於團隊 "payments"
    And   團隊 "payments" 產生 TeamScopeRegistered 事件

  Scenario: 非該團隊管理者註冊 scope — 拒絕
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
      | orders   | consumer-ord | bob   |
    And   操作者為團隊管理者 "bob"
    When  操作者為團隊 "payments" 註冊 scope "payments:read"
    Then  回應為錯誤 403 FORBIDDEN

  Scenario: scope 名稱格式不符 — 拒絕註冊
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
    And   操作者為團隊管理者 "alice"
    When  操作者為團隊 "payments" 註冊 scope "Payments Read"
    Then  回應為錯誤 400 VALIDATION_ERROR:scope_name_invalid

  Scenario: scope 名稱已存在 — 拒絕註冊
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
    And   Scope Registry 有無擁有者的 scope "payments:read"
    And   操作者為團隊管理者 "alice"
    When  操作者為團隊 "payments" 註冊 scope "payments:read"
    Then  回應為錯誤 409 SCOPE_NAME_DUPLICATE

  Scenario: PlatformAdmin 指派無主 scope 的擁有團隊 — 成功
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
    And   Scope Registry 有無擁有者的 scope "legacy:read"
    And   操作者為 Platform Admin
    When  操作者將 scope "legacy:read" 的擁有者指派為團隊 "payments"
    Then  scope "legacy:read" 屬於團隊 "payments"

  Scenario: Consumer 查詢團隊列表 — 看不到其他團隊的管理者名單
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
      | orders   | consumer-ord | bob   |
    And   操作者為團隊管理者 "bob"
    When  操作者查詢團隊列表
    Then  列表中團隊 "payments" 只有 id 與名稱
    And   列表中團隊 "orders" 的管理者為 "bob"

  Scenario: 查詢 scope 清單 — 看不到其他租戶團隊的 scope
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
    And   團隊 "payments" 擁有 scope "payments:read"
    And   租戶 "tenant-B" 的團隊擁有 scope "secret:read"
    And   Scope Registry 有無擁有者的 scope "legacy:read"
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者查詢 scope 清單
    Then  scope 清單依序為 "legacy:read,payments:read"
