# 場景來源：docs/design/api-spec.md §2.1 與各端點 Authorization 列（ADR-033 §1(b)、§2）
Feature: 授權邊界

  # --- 租戶隔離（§2.1 TenantId 交叉驗證） ---

  @ignore
  Scenario: TenantAdmin 撤銷其他租戶的金鑰 — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為租戶 "tenant-B" 的 TenantAdmin
    When  操作者撤銷 "key-A"，原因為「越權嘗試」
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   "key-A" 的狀態仍為 Active

  @ignore
  Scenario: Consumer 在其他 Consumer 路徑下建立金鑰 — 拒絕
    Given 租戶 "tenant-A" 狀態為 Active
    And   Consumer "consumer-1" 屬於 "tenant-A"
    And   Consumer "consumer-2" 屬於 "tenant-A"
    And   Scopes "orders:read", "orders:write" 已在 Scope Registry 註冊
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-1"
    When  操作者在 Consumer "consumer-2" 路徑下建立金鑰
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   "consumer-2" 沒有任何金鑰

  # --- 角色（各端點 Authorization 列） ---

  @ignore
  Scenario: Consumer 撤銷金鑰 — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為租戶 "tenant-A" 的 Consumer "any-consumer"
    When  操作者撤銷 "key-A"，原因為「自行撤銷」
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   "key-A" 的狀態仍為 Active

  @ignore
  Scenario: SecurityAdmin 建立金鑰 — 拒絕
    Given 租戶 "tenant-A" 狀態為 Active
    And   Consumer "consumer-1" 屬於 "tenant-A"
    And   Scopes "orders:read", "orders:write" 已在 Scope Registry 註冊
    And   操作者為 Security Admin
    When  操作者在 Consumer "consumer-1" 路徑下建立金鑰
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   "consumer-1" 沒有任何金鑰

  @ignore
  Scenario: PlatformAdmin 可操作任一租戶
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為 Platform Admin
    When  操作者對 "key-A" 發起輪替
    Then  "key-A" 狀態變為 Rotating

  # --- 缺少 claim 一律拒絕 ---

  @ignore
  Scenario: TenantAdmin token 缺少 tenantId claim — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為缺少 tenantId claim 的 TenantAdmin
    When  操作者撤銷 "key-A"，原因為「缺少 claim」
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   "key-A" 的狀態仍為 Active

  @ignore
  Scenario: Consumer token 缺少 consumerId claim 輪替金鑰 — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為缺少 consumerId claim 的 Consumer
    When  操作者對 "key-A" 發起輪替
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   "key-A" 的狀態仍為 Active

  @ignore
  Scenario: Consumer token 缺少 consumerId claim 更新 IP 白名單 — 拒絕
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   操作者為缺少 consumerId claim 的 Consumer
    When  操作者將 "key-A" 的 IP 白名單更新為 ["10.0.0.0/8"]
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   "key-A" 的 AccessPolicy 未被變更

  @ignore
  Scenario: Consumer 更新他人金鑰的 IP 白名單 — 拒絕
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-2"
    When  操作者將 "key-A" 的 IP 白名單更新為 ["10.0.0.0/8"]
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   "key-A" 的 AccessPolicy 未被變更

  # --- 認證 ---

  @ignore
  Scenario: 未帶 token — 401
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者未帶 token
    When  操作者撤銷 "key-A"，原因為「匿名嘗試」
    Then  呼叫被拒絕，回應為 401 UNAUTHORIZED
    And   "key-A" 的狀態仍為 Active

  @ignore
  Scenario: 匿名呼叫洩漏金鑰端點 — 401
    Given 金鑰 "key-A"（prefix "pk_live_abc"）狀態為 Active
    And   操作者未帶 token
    When  呼叫者回報 prefix "pk_live_abc" 外洩
    Then  呼叫被拒絕，回應為 401 UNAUTHORIZED
    And   "key-A" 的狀態仍為 Active
