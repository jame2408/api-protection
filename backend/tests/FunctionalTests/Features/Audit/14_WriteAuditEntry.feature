# 場景來源：docs/bdd/audit-compliance.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 審計記錄寫入

  # --- 各整合通道的代表場景 ---

  @ignore
  Scenario: Key Lifecycle 建立事件 → 產生審計記錄（I3）
    Given Key Lifecycle 發布 KeyCreated 事件，keyId "key-A", tenantId "tenant-A"
    When  Audit 接收到該事件
    Then  系統建立 AuditEntry：action 為 KEY_CREATED, resourceType 為 "ApiKey", resourceId 為 "key-A"
    And   snapshotBefore 為 null，snapshotAfter 為完整金鑰屬性（不含 hash）
    And   tenantId 為 "tenant-A"

  @ignore
  Scenario: Key Lifecycle 狀態變更事件 → 包含 before/after 與 reason（I3）
    Given Key Lifecycle 發布 KeyRevoked 事件，keyId "key-A", previousStatus Active, reason "安全疑慮"
    When  Audit 接收到該事件
    Then  系統建立 AuditEntry：action 為 KEY_REVOKED
    And   snapshotBefore 為 { status: Active }，snapshotAfter 為 { status: Revoked }
    And   reason 為「安全疑慮」

  @ignore
  Scenario: Access Policy 變更事件 → 產生審計記錄（I5）
    Given Access Policy 發布 PolicyUpdated 事件，changedFields ["ipAllowlist"], 含 before 和 after
    When  Audit 接收到該事件
    Then  系統建立 AuditEntry：action 為 POLICY_UPDATED, resourceType 為 "AccessPolicy"
    And   snapshotBefore 和 snapshotAfter 分別反映修改前後的 ipAllowlist

  @ignore
  Scenario: Monitoring 偵測事件 → 產生審計記錄（I9）
    Given Monitoring 發布 AnomalyDetected 事件，keyId "key-B", ruleId "high-failure-rate"
    When  Audit 接收到該事件
    Then  系統建立 AuditEntry：action 為 ANOMALY_DETECTED, resourceType 為 "ApiKey"
    And   snapshotBefore 為 null，snapshotAfter 包含偵測 details

  # --- 不變條件反向 ---

  @ignore
  Scenario: 重複事件 — 冪等跳過
    Given Audit 已存在 eventId "evt-123" 的 AuditEntry
    When  系統再次投遞 eventId "evt-123" 的事件
    Then  不建立新的 AuditEntry，直接 ACK

  @ignore
  Scenario: 事件缺少 tenantId — 拒絕寫入
    Given 收到一筆事件，tenantId 為空
    When  Audit 嘗試處理該事件
    Then  寫入失敗，事件進入 DLQ 待人工處理
