# 場景來源：docs/design/api-spec.md §2.3 分頁與各查詢端點（§3.1.2／3.1.6／3.1.7／3.2.2／3.2.3／3.3.1／3.4.2／3.4.5）
Feature: 查詢端點

  # --- 租戶（§3.1.2） ---

  @ignore
  Scenario: Platform Admin 查詢租戶 — 回傳租戶資料
    Given 租戶 "tenant-A" 狀態為 Active
    And   操作者為 Platform Admin
    When  操作者查詢租戶 "tenant-A"
    Then  回應的租戶資料與 "tenant-A" 相符

  @ignore
  Scenario: 查詢不存在的租戶 — 404
    Given 操作者為 Platform Admin
    When  操作者查詢租戶 "tenant-X"
    Then  查詢被拒絕，回應為 404 NOT_FOUND

  # --- Consumer（§3.1.6／3.1.7） ---

  @ignore
  Scenario: 查詢 Consumer 列表 — 分頁且只含本租戶
    Given 租戶 "tenant-A" 有 3 個 Consumer，另一個租戶有 1 個
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者以每頁 2 筆逐頁查詢 Consumer 列表
    Then  共 2 頁取得 "tenant-A" 的 3 個 Consumer，totalCount 為 3

  @ignore
  Scenario: Consumer 查詢 Consumer 列表 — 拒絕
    Given Consumer "consumer-1" 存在且屬於 "tenant-A"
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-1"
    When  操作者查詢 Consumer 列表
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  @ignore
  Scenario: Consumer 查詢自身資料
    Given Consumer "consumer-1" 存在且屬於 "tenant-A"
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-1"
    When  操作者查詢 Consumer "consumer-1"
    Then  回應的 Consumer 資料與 "consumer-1" 相符

  @ignore
  Scenario: 查詢其他租戶的 Consumer — 404
    Given 租戶 "tenant-A" 狀態為 Active
    And   Consumer "consumer-9" 不屬於 "tenant-A"
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者查詢 Consumer "consumer-9"
    Then  查詢被拒絕，回應為 404 NOT_FOUND

  # --- 金鑰列表（§3.2.2） ---

  @ignore
  Scenario: 金鑰列表 — 依 environment 與 status 篩選
    Given "consumer-1" 有下列金鑰
      | name | environment | status    |
      | k1   | Production  | Active    |
      | k2   | Sandbox     | Active    |
      | k3   | Production  | Suspended |
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者查詢 "consumer-1" 的金鑰列表，條件為 "environment=Production&status=Active"
    Then  列表只含金鑰 "k1"
    And   回應不含任何金鑰秘密

  @ignore
  Scenario: 金鑰列表 — 分頁
    Given "consumer-1" 有下列金鑰
      | name | environment | status |
      | k1   | Production  | Active |
      | k2   | Production  | Active |
      | k3   | Sandbox     | Active |
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-1"
    When  操作者以每頁 2 筆逐頁查詢 "consumer-1" 的金鑰列表
    Then  共 2 頁取得 3 把不重複的金鑰，totalCount 為 3

  @ignore
  Scenario: Consumer 查詢其他 Consumer 的金鑰列表 — 拒絕
    Given "consumer-1" 有下列金鑰
      | name | environment | status |
      | k1   | Production  | Active |
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-2"
    When  操作者查詢 "consumer-1" 的金鑰列表，條件為 ""
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  # --- 金鑰詳情（§3.2.3） ---

  @ignore
  Scenario: 查詢金鑰詳情 — 欄位齊全且不含秘密
    Given 金鑰 "key-A" 狀態為 Active
    And   金鑰 "key-A" 最後使用時間為 "2024-01-20T08:30:00Z"
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者查詢金鑰 "key-A"
    Then  回應為 "key-A" 的完整詳情，最後使用時間為 "2024-01-20T08:30:00Z"
    And   回應不含任何金鑰秘密

  @ignore
  Scenario: 以其他租戶路徑查詢金鑰 — 404
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為租戶 "tenant-B" 的 TenantAdmin
    When  操作者查詢金鑰 "key-A"
    Then  查詢被拒絕，回應為 404 NOT_FOUND

  @ignore
  Scenario: Consumer 查詢他人金鑰 — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-2"
    When  操作者查詢金鑰 "key-A"
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  # --- 存取策略（§3.3.1） ---

  @ignore
  Scenario: 擁有者查詢金鑰的存取策略
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   操作者為租戶 "tenant-A" 的 Consumer "any-consumer"
    When  操作者查詢金鑰 "key-A" 的存取策略
    Then  回應為 "key-A" 的系統預設存取策略

  @ignore
  Scenario: Consumer 查詢他人金鑰的存取策略 — 拒絕
    Given 金鑰 "key-A" 的 AccessPolicy 存在
    And   操作者為租戶 "tenant-A" 的 Consumer "consumer-2"
    When  操作者查詢金鑰 "key-A" 的存取策略
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  # --- 偵測規則（§3.4.1／3.4.2） ---

  @ignore
  Scenario: 查詢偵測規則列表 — 依啟用狀態篩選
    Given 偵測規則 "active-rule" 為啟用、"inactive-rule" 為停用
    And   操作者為 Security Admin
    When  操作者查詢偵測規則列表，條件為 "isActive=false"
    Then  列表只含規則 "inactive-rule"

  @ignore
  Scenario: TenantAdmin 查詢偵測規則 — 拒絕
    Given 操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者查詢偵測規則列表，條件為 ""
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  @ignore
  Scenario: TenantAdmin 建立偵測規則 — 拒絕
    Given 操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者建立一條偵測規則
    Then  呼叫被拒絕，回應為 403 FORBIDDEN
    And   沒有任何偵測規則被建立

  # --- 安全警報（§3.4.5） ---

  @ignore
  Scenario: 警報列表 — 依 status、severity 與 keyId 篩選
    Given 租戶 "tenant-A" 有下列警報
      | alias | severity | status | key |
      | a1    | High     | Open   | K1  |
      | a2    | Medium   | Open   | K1  |
      | a3    | High     | Open   | K2  |
      | a4    | High     | Resolved | K1 |
    And   操作者為租戶 "tenant-A" 的 TenantAdmin
    When  操作者查詢警報列表，條件為 status "Open"、severity "High"、金鑰 "K1"
    Then  列表只含警報 "a1"，附規則名稱與量測細節

  @ignore
  Scenario: 警報列表 — 不含其他租戶的警報
    Given 租戶 "tenant-A" 有下列警報
      | alias | severity | status | key |
      | a1    | High     | Open   | K1  |
    And   租戶 "tenant-B" 有下列警報
      | alias | severity | status | key |
      | b1    | High     | Open   | K2  |
    And   操作者為租戶 "tenant-B" 的 TenantAdmin
    When  操作者查詢警報列表
    Then  列表只含警報 "b1"，附規則名稱與量測細節
