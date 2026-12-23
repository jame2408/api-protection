# 場景來源：docs/design/api-spec.md §3.1.2a／3.2.2a／3.2.11（ADR-034 §2）
Feature: 管理介面查詢端點

  # --- 租戶列表（§3.1.2a） ---

  Scenario: Platform Admin 查詢租戶列表 — 分頁回傳所有租戶
    Given 系統有下列租戶
      | tenantId | name    | status    |
      | t-1      | Acme    | Active    |
      | t-2      | Globex  | Suspended |
      | t-3      | Initech | Active    |
    And   操作者為 Platform Admin
    When  操作者以每頁 2 筆逐頁查詢租戶列表
    Then  共 2 頁，租戶依序為 "t-3,t-2,t-1"

  Scenario: Security Admin 依 status 與 name 篩選租戶
    Given 系統有下列租戶
      | tenantId | name        | status    |
      | t-1      | Acme Retail | Active    |
      | t-2      | Acme Bank   | Suspended |
      | t-3      | Globex      | Active    |
    And   操作者為 Security Admin
    When  操作者查詢租戶列表，條件為 "status=Active&name=aCME"
    Then  租戶列表依序為 "t-1"

  Scenario: 租戶名稱篩選的萬用字元視為一般字元
    Given 系統有下列租戶
      | tenantId | name    | status |
      | t-1      | a_b     | Active |
      | t-2      | axb     | Active |
      | t-3      | 100%    | Active |
      | t-4      | 1000    | Active |
      | t-5      | c\d     | Active |
    And   操作者為 Platform Admin
    When  操作者查詢租戶列表，名稱包含 "a_b"
    Then  租戶列表依序為 "t-1"
    When  操作者查詢租戶列表，名稱包含 "0%"
    Then  租戶列表依序為 "t-3"
    When  操作者查詢租戶列表，名稱包含 "c\d"
    Then  租戶列表依序為 "t-5"

  Scenario: TenantAdmin 查詢租戶列表 — 拒絕
    Given 操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者查詢租戶列表，條件為 ""
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  # --- 跨 Consumer 金鑰搜尋（§3.2.2a） ---

  Scenario: TenantAdmin 搜尋全租戶金鑰 — 跨 Consumer 分頁且不含其他租戶
    Given 系統有下列金鑰
      | name | tenantId | consumerId | environment | status | createdAt  | expiresAt  | lastUsedAt |
      | k1   | tenant-A | consumer-1 | Production  | Active | 2024-01-01 | 2030-01-01 | 2024-05-01 |
      | k2   | tenant-A | consumer-2 | Sandbox     | Active | 2024-01-02 | 2030-01-01 |            |
      | k3   | tenant-A | consumer-1 | Sandbox     | Active | 2024-01-03 | 2030-01-01 |            |
      | k4   | tenant-B | consumer-9 | Production  | Active | 2024-01-04 | 2030-01-01 |            |
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者以每頁 2 筆逐頁搜尋 "tenant-A" 的金鑰
    Then  共 2 頁，金鑰依序為 "k3,k2,k1"
    And   每把金鑰附所屬 Consumer 與列表欄位
    And   回應不含任何金鑰秘密

  Scenario: 金鑰搜尋 — 依 status、environment、consumerId 與 name 篩選
    Given 系統有下列金鑰
      | name           | tenantId | consumerId | environment | status    | createdAt  | expiresAt  | lastUsedAt |
      | order-api      | tenant-A | consumer-1 | Production  | Active    | 2024-01-01 | 2030-01-01 |            |
      | order-old      | tenant-A | consumer-1 | Production  | Suspended | 2024-01-02 | 2030-01-01 |            |
      | order-test     | tenant-A | consumer-1 | Sandbox     | Active    | 2024-01-03 | 2030-01-01 |            |
      | order-partner  | tenant-A | consumer-2 | Production  | Active    | 2024-01-04 | 2030-01-01 |            |
      | billing-api    | tenant-A | consumer-1 | Production  | Active    | 2024-01-05 | 2030-01-01 |            |
    And   操作者為 Security Admin
    When  操作者搜尋 "tenant-A" 的金鑰，條件為 "status=Active&environment=Production&consumerId=consumer-1&name=ORDER"
    Then  金鑰搜尋結果依序為 "order-api"

  Scenario: 金鑰搜尋 — 依到期時間篩選
    Given 系統有下列金鑰
      | name  | tenantId | consumerId | environment | status | createdAt  | expiresAt  | lastUsedAt |
      | soon  | tenant-A | consumer-1 | Production  | Active | 2024-01-01 | 2030-01-09 |            |
      | edge  | tenant-A | consumer-1 | Production  | Active | 2024-01-02 | 2030-01-10 |            |
      | later | tenant-A | consumer-1 | Production  | Active | 2024-01-03 | 2030-01-11 |            |
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者搜尋 "tenant-A" 的金鑰，條件為 "expiresBefore=2030-01-10T00:00:00Z"
    Then  金鑰搜尋結果依序為 "soon"

  Scenario: 金鑰搜尋 — 依未使用時間篩選
    Given 系統有下列金鑰
      | name           | tenantId | consumerId | environment | status | createdAt  | expiresAt  | lastUsedAt |
      | stale-used     | tenant-A | consumer-1 | Production  | Active | 2024-01-01 | 2030-01-01 | 2024-02-01 |
      | recently-used  | tenant-A | consumer-1 | Production  | Active | 2024-01-02 | 2030-01-01 | 2024-04-01 |
      | used-at-edge   | tenant-A | consumer-1 | Production  | Active | 2024-01-03 | 2030-01-01 | 2024-03-01 |
      | never-used-old | tenant-A | consumer-1 | Production  | Active | 2024-01-04 | 2030-01-01 |            |
      | never-used-new | tenant-A | consumer-1 | Production  | Active | 2024-03-02 | 2030-01-01 |            |
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者搜尋 "tenant-A" 的金鑰，條件為 "unusedSince=2024-03-01T00:00:00Z"
    Then  金鑰搜尋結果依序為 "never-used-old,stale-used"

  Scenario: TenantAdmin 搜尋其他租戶的金鑰 — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為租戶 "tenant-B" 的 TenantAdmin
    When  操作者搜尋 "tenant-A" 的金鑰，條件為 ""
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  Scenario: Consumer 搜尋全租戶金鑰 — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為租戶 "tenant-A" 的 Consumer "any-consumer"
    When  操作者搜尋 "tenant-A" 的金鑰，條件為 ""
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  # --- Scope 清單（§3.2.11） ---

  Scenario: Consumer 查詢 scope 清單 — 依名稱排序
    Given Scopes "payments:read", "orders:write" 已在 Scope Registry 註冊
    And   Scopes "orders:read", "Reports:read" 已在 Scope Registry 註冊
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-1"
    When  操作者查詢 scope 清單
    Then  scope 清單依序為 "Reports:read,orders:read,orders:write,payments:read"

  Scenario: System 查詢 scope 清單 — 拒絕
    Given 操作者為 System 服務
    When  操作者查詢 scope 清單
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  # --- SecurityAdmin 調查用唯讀（ADR-034 §2） ---

  Scenario: Security Admin 查詢金鑰、存取策略與 Consumer — 唯讀
    Given Consumer "any-consumer" 存在且屬於 "tenant-A"
    And   金鑰 "key-A" 的 AccessPolicy 存在
    And   金鑰 "key-A" 最後使用時間為 "2024-01-20T08:30:00Z"
    And   操作者為 Security Admin
    When  操作者查詢金鑰 "key-A"
    Then  回應為 "key-A" 的完整詳情，最後使用時間為 "2024-01-20T08:30:00Z"
    When  操作者查詢金鑰 "key-A" 的存取策略
    Then  回應為 "key-A" 的系統預設存取策略
    When  操作者查詢 Consumer 列表
    Then  Consumer 列表只含 "any-consumer"
    When  操作者查詢 Consumer "any-consumer"
    Then  回應的 Consumer 資料與 "any-consumer" 相符
