# 場景來源：docs/bdd/monitoring-detection.md（逐字晉升，2026-12-23 依使用者委派）
Feature: 異常偵測與自動防禦

  # --- 偵測觸發 ---

  @ignore
  Scenario: 靜態閾值觸發 — 自動鎖定金鑰
    Given 偵測規則 "high-failure-rate" 為啟用狀態：metric AUTH_FAILURE_RATE, window 5min, operator GT, threshold 50%, action Lock
    And   金鑰 "key-A" 在過去 5 分鐘內驗證失敗率為 65%
    When  Detection Engine 評估規則
    Then  系統建立 SecurityAlert，status 為 Open，關聯 "key-A" 和 "high-failure-rate"
    And   系統呼叫 Key Lifecycle LockKey（I6），鎖定 "key-A"
    And   系統發布 AnomalyDetected 事件

  @ignore
  Scenario: 基線倍率觸發 — 通知 Security Admin
    Given 偵測規則 "spike-detection" 為啟用狀態：metric REQUEST_RATE, window 10min, operator GT, threshold baseline P95 × 3, action Notify
    And   金鑰 "key-B" 的 baseline P95 請求速率為 100 RPS
    And   "key-B" 當前請求速率為 350 RPS（超過 P95 × 3 = 300）
    When  Detection Engine 評估規則
    Then  系統建立 SecurityAlert，status 為 Open
    And   系統發送通知給 Security Admin
    And   系統發布 AnomalyDetected 事件

  @ignore
  Scenario: Impossible Travel 偵測
    Given 偵測規則 "impossible-travel" 為啟用狀態：metric GEO_DISTANCE, window 1min, operator GT, threshold 500km, action Lock
    And   金鑰 "key-C" 在 1 分鐘內從台北和紐約發出請求（距離 > 500km）
    When  Detection Engine 評估規則
    Then  系統建立 SecurityAlert，status 為 Open
    And   系統呼叫 Key Lifecycle LockKey（I6），鎖定 "key-C"
    And   系統發布 ImpossibleTravelDetected 事件

  # --- 不觸發 ---

  @ignore
  Scenario: 指標未超過閾值 — 不觸發
    Given 偵測規則 "high-failure-rate" 為啟用狀態：threshold 50%
    And   金鑰 "key-A" 在過去 5 分鐘內驗證失敗率為 30%
    When  Detection Engine 評估規則
    Then  不建立 SecurityAlert，不執行任何 action

  @ignore
  Scenario: Cooldown 內同一規則 + 同一金鑰 — 不重複觸發
    Given 偵測規則 "high-failure-rate" 的 cooldown 為 30 分鐘
    And   "high-failure-rate" 在 10 分鐘前已對 "key-A" 觸發過 Alert
    And   "key-A" 的驗證失敗率仍超過閾值
    When  Detection Engine 評估規則
    Then  不為 "key-A" 建立新的 SecurityAlert（cooldown 期間內）

  @ignore
  Scenario: 規則已停用 — 不評估
    Given 偵測規則 "high-failure-rate" 的 isActive 為 false
    And   金鑰 "key-A" 的驗證失敗率超過閾值
    When  Detection Engine 評估規則
    Then  "high-failure-rate" 被跳過，不建立任何 Alert

  # --- LockKey 呼叫失敗 ---

  @ignore
  Scenario: LockKey 呼叫失敗 — 重試後進入 DLQ
    Given Detection Engine 觸發 Lock action 對 "key-A"
    And   Key Lifecycle LockKey API 連續 3 次回傳錯誤
    When  Detection Engine 重試 3 次（指數退避）均失敗
    Then  該鎖定請求進入 DLQ
    And   系統發出 Critical 等級告警
