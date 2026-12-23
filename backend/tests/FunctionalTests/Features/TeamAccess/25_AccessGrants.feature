# 場景來源：role-management discovery R9／R11／R12／H1／H2／H4／H6；ADR-035 §1、§2；docs/detailed-design/team-access.md §2
Feature: 跨團隊存取授權

  Background:
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
      | orders   | consumer-ord | bob   |
    And   團隊 "payments" 擁有 scope "payments:read"
    And   團隊 "payments" 擁有 scope "payments:write"

  @ignore
  Scenario: 使用方團隊管理者申請存取 — 成功
    Given 操作者為團隊管理者 "bob"
    When  操作者代表團隊 "orders" 向 "payments" 申請 scope "payments:read"
    Then  授權狀態為 Requested，scope 為 "payments:read"
    And   該授權產生 AccessRequested 事件

  @ignore
  Scenario: 申請不屬於提供方的 scope — 拒絕
    Given Scope Registry 有無擁有者的 scope "legacy:read"
    And   操作者為團隊管理者 "bob"
    When  操作者代表團隊 "orders" 向 "payments" 申請 scope "legacy:read"
    Then  回應為錯誤 422 SCOPE_NOT_OWNED_BY_PROVIDER

  @ignore
  Scenario: 同一對團隊已有待審申請 — 拒絕重複申請
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Requested
    And   操作者為團隊管理者 "bob"
    When  操作者代表團隊 "orders" 向 "payments" 申請 scope "payments:write"
    Then  回應為錯誤 409 ACCESS_GRANT_ALREADY_EXISTS

  @ignore
  Scenario: 非使用方團隊管理者代為申請 — 拒絕
    Given 操作者為團隊管理者 "alice"
    When  操作者代表團隊 "orders" 向 "payments" 申請 scope "payments:read"
    Then  回應為錯誤 403 FORBIDDEN

  @ignore
  Scenario: 提供方團隊管理者核准 — 授權生效
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Requested
    And   操作者為團隊管理者 "alice"
    When  操作者核准該授權
    Then  授權狀態為 Active，scope 為 "payments:read"
    And   該授權產生 AccessApproved 事件

  @ignore
  Scenario: 不在管理者名單內的 TenantAdmin 核准 — 拒絕
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Requested
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者核准該授權
    Then  回應為錯誤 403 FORBIDDEN

  @ignore
  Scenario: 提供方拒絕申請 — 保留紀錄且可重新申請
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Requested
    And   操作者為團隊管理者 "alice"
    When  操作者拒絕該授權，原因為「用途不明」
    Then  授權狀態為 Rejected，裁決原因為「用途不明」
    And   該授權產生 AccessRejected 事件
    And   團隊 "orders" 的管理者 "bob" 可以再次向 "payments" 申請 scope "payments:read"

  @ignore
  Scenario: 拒絕未附原因 — 拒絕操作
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Requested
    And   操作者為團隊管理者 "alice"
    When  操作者拒絕該授權，原因為「」
    Then  回應為錯誤 400 VALIDATION_ERROR:reason_empty

  @ignore
  Scenario: 使用方申請修改生效中的授權 — 待審
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    And   操作者為團隊管理者 "bob"
    When  操作者申請將該授權的 scope 改為 "payments:read,payments:write"
    Then  授權狀態為 Active，scope 為 "payments:read"
    And   授權的待審 scope 為 "payments:read,payments:write"
    And   該授權產生 AccessGrantAmendmentRequested 事件

  @ignore
  Scenario: 提供方核准修改 — scope 取代
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    And   該授權有待審修改 "payments:read,payments:write"
    And   操作者為團隊管理者 "alice"
    When  操作者核准該授權的修改
    Then  授權狀態為 Active，scope 為 "payments:read,payments:write"
    And   授權沒有待審 scope
    And   該授權產生 AccessGrantAmended 事件

  @ignore
  Scenario: 提供方拒絕修改 — 原授權不變
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    And   該授權有待審修改 "payments:read,payments:write"
    And   操作者為團隊管理者 "alice"
    When  操作者拒絕該授權的修改，原因為「不開放寫入」
    Then  授權狀態為 Active，scope 為 "payments:read"
    And   授權沒有待審 scope
    And   該授權產生 AccessGrantAmendmentRejected 事件

  @ignore
  Scenario: 提供方收回授權 — 授權失效
    Given "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    And   操作者為團隊管理者 "alice"
    When  操作者收回該授權，原因為「金鑰外洩」
    Then  授權狀態為 Revoked，裁決原因為「金鑰外洩」
    And   該授權產生 AccessGrantRevoked 事件

  @ignore
  Scenario: 查詢授權 — 只看得到與自己團隊相關者
    Given 租戶 "tenant-A" 另有團隊 "reports"，Consumer 為 "consumer-rep"，管理者為 "erin"
    And   "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    And   "reports" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Requested
    And   操作者為團隊管理者 "bob"
    When  操作者查詢授權列表
    Then  授權列表的使用方團隊依序為 "orders"
    And   操作者查詢 "reports" 的授權被拒絕，回應為 403 FORBIDDEN
