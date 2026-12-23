# 場景來源：ADR-035 §6；docs/detailed-design/team-access.md §1
Feature: scope 核可與歸屬變更

  Background:
    Given 租戶 "tenant-A" 有下列團隊
      | team     | consumer     | admin |
      | payments | consumer-pay | alice |
      | orders   | consumer-ord | bob   |

  Scenario: 團隊註冊的 scope 待核可 — 不能用來建立金鑰
    Given 操作者為團隊管理者 "alice"
    When  操作者為團隊 "payments" 註冊 scope "payments:read"
    Then  scope "payments:read" 的狀態為 Pending
    When  "payments" 建立金鑰 "key-A"，scope 為 "payments:read"，不帶授權
    Then  回應為錯誤 422 SCOPE_NOT_FOUND

  @ignore
  Scenario: 待核可的 scope 不出現在可指派清單
    Given 團隊 "payments" 有待核可的 scope "payments:read"
    And   團隊 "payments" 擁有 scope "payments:write"
    And   操作者為團隊管理者 "alice"
    When  操作者查詢 scope 清單
    Then  scope 清單依序為 "payments:write"
    And   團隊 "payments" 的 scope 依序為 "payments:read=Pending,payments:write=Approved"

  @ignore
  Scenario: 待核可的 scope 不能申請授權
    Given 團隊 "payments" 有待核可的 scope "payments:read"
    And   操作者為團隊管理者 "bob"
    When  操作者代表團隊 "orders" 向 "payments" 申請 scope "payments:read"
    Then  回應為錯誤 422 SCOPE_NOT_OWNED_BY_PROVIDER

  @ignore
  Scenario: PlatformAdmin 核可待核可的 scope — 之後可用於金鑰
    Given 團隊 "payments" 有待核可的 scope "payments:read"
    And   操作者為 Platform Admin
    When  操作者核可 scope "payments:read"
    Then  scope "payments:read" 的狀態為 Approved
    And   團隊 "payments" 產生 scope 事件 ScopeApproved
    And   團隊管理者 "alice" 可以用 scope "payments:read" 建立金鑰

  @ignore
  Scenario: 核可非待核可的 scope — 拒絕
    Given 團隊 "payments" 擁有 scope "payments:read"
    And   操作者為 Platform Admin
    When  操作者核可 scope "payments:read"
    Then  回應為錯誤 409 INVALID_STATE_TRANSITION

  @ignore
  Scenario: PlatformAdmin 拒絕待核可的 scope — 名稱可再註冊
    Given 團隊 "payments" 有待核可的 scope "payments:read"
    And   操作者為 Platform Admin
    When  操作者拒絕 scope "payments:read"，原因為「名稱屬於其他服務」
    Then  scope "payments:read" 不存在
    And   團隊 "payments" 產生 scope 事件 ScopeRejected
    And   團隊管理者 "bob" 可以為團隊 "orders" 註冊 scope "payments:read"

  @ignore
  Scenario: 拒絕 scope 未附原因 — 拒絕操作
    Given 團隊 "payments" 有待核可的 scope "payments:read"
    And   操作者為 Platform Admin
    When  操作者拒絕 scope "payments:read"，原因為「」
    Then  回應為錯誤 400 VALIDATION_ERROR:reason_empty
    And   scope "payments:read" 的狀態為 Pending

  @ignore
  Scenario: PlatformAdmin 查詢待核可清單
    Given 團隊 "payments" 有待核可的 scope "payments:read"
    And   團隊 "orders" 擁有 scope "orders:read"
    And   Scope Registry 有無擁有者的 scope "legacy:read"
    And   操作者為 Platform Admin
    When  操作者查詢 scope 登錄，條件為 "status=Pending"
    Then  scope 登錄依序為 "payments:read"
    And   scope 登錄中 "payments:read" 的擁有團隊為 "payments"，租戶為 "tenant-A"

  @ignore
  Scenario: SecurityAdmin 可查詢無主清單但不能核可
    Given 團隊 "orders" 擁有 scope "orders:read"
    And   Scope Registry 有無擁有者的 scope "legacy:read"
    And   操作者為 Security Admin
    When  操作者查詢 scope 登錄，條件為 "owned=false"
    Then  scope 登錄依序為 "legacy:read"
    When  操作者核可 scope "legacy:read"
    Then  回應為錯誤 403 FORBIDDEN

  @ignore
  Scenario: PlatformAdmin 轉移 scope 擁有者 — 成功
    Given 團隊 "payments" 擁有 scope "payments:read"
    And   操作者為 Platform Admin
    When  操作者將 scope "payments:read" 的擁有者指派為團隊 "orders"
    Then  scope "payments:read" 屬於團隊 "orders"
    And   團隊 "orders" 產生 scope 事件 ScopeOwnerChanged

  @ignore
  Scenario: PlatformAdmin 將 scope 收回為無主 — 成功
    Given 團隊 "payments" 擁有 scope "payments:read"
    And   操作者為 Platform Admin
    When  操作者收回 scope "payments:read" 的擁有者
    Then  scope "payments:read" 沒有擁有者
    And   團隊 "payments" 產生 scope 事件 ScopeOwnerChanged

  @ignore
  Scenario: 指派擁有者會使他人金鑰無法輪替 — 要求確認
    Given Scope Registry 有無擁有者的 scope "legacy:read"
    And   "orders" 持有無授權的金鑰 "key-A"，scope 為 "legacy:read"
    And   操作者為 Platform Admin
    When  操作者將 scope "legacy:read" 的擁有者指派為團隊 "payments"
    Then  回應為錯誤 409 SCOPE_IN_USE
    And   回應指出受影響 1 把金鑰、1 個租戶
    And   scope "legacy:read" 沒有擁有者

  @ignore
  Scenario: 確認後指派擁有者 — 既有金鑰不受影響
    Given Scope Registry 有無擁有者的 scope "legacy:read"
    And   "orders" 持有無授權的金鑰 "key-A"，scope 為 "legacy:read"
    And   操作者為 Platform Admin
    When  操作者確認將 scope "legacy:read" 的擁有者指派為團隊 "payments"
    Then  scope "legacy:read" 屬於團隊 "payments"
    And   "key-A" 的狀態仍為 Active

  @ignore
  Scenario: 生效授權包含該 scope — 不可轉移
    Given 團隊 "payments" 擁有 scope "payments:read"
    And   "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Active
    And   操作者為 Platform Admin
    When  操作者確認將 scope "payments:read" 的擁有者指派為團隊 "orders"
    Then  回應為錯誤 409 SCOPE_IN_ACTIVE_GRANT
    And   scope "payments:read" 的擁有團隊仍為 "payments"

  @ignore
  Scenario: scope 已不屬於提供方 — 不能核准申請
    Given 團隊 "payments" 擁有 scope "payments:read"
    And   "orders" 向 "payments" 申請 scope "payments:read" 的授權狀態為 Requested
    And   操作者為 Platform Admin
    When  操作者收回 scope "payments:read" 的擁有者
    Given 操作者為團隊管理者 "alice"
    When  操作者核准該授權
    Then  回應為錯誤 422 SCOPE_NOT_OWNED_BY_PROVIDER
