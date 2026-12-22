# 場景來源：docs/bdd/monitoring-detection.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 使用基線管理

  @ignore
  Scenario: 金鑰建立 — 開始基線觀察期
    Given Key Lifecycle 發布 KeyCreated 事件，keyId 為 "key-A"
    When  Monitoring 接收到事件
    Then  系統為 "key-A" 建立 UsageBaseline，標記為觀察期
    And   開始收集原始指標資料

  @ignore
  Scenario: 金鑰撤銷或到期 — 停止計算並歸檔
    Given "key-A" 已有 UsageBaseline
    And   Key Lifecycle 發布 KeyRevoked 事件，keyId 為 "key-A"
    When  Monitoring 接收到事件
    Then  系統停止 "key-A" 的 baseline 計算
    And   歸檔既有 baseline 資料

  @ignore
  Scenario: 金鑰被鎖定 — 暫停基線更新
    Given "key-A" 已有 UsageBaseline
    And   Key Lifecycle 發布 KeyLocked 事件，keyId 為 "key-A"
    When  Monitoring 接收到事件
    Then  系統暫停 "key-A" 的 baseline 更新（鎖定期間流量不納入計算）

  @ignore
  Scenario: 金鑰解鎖 — 恢復基線計算
    Given "key-A" 的 baseline 更新已暫停
    And   Key Lifecycle 發布 KeyUnlocked 事件，keyId 為 "key-A"
    When  Monitoring 接收到事件
    Then  系統恢復 "key-A" 的 baseline 計算
