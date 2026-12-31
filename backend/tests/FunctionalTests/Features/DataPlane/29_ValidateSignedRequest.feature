# 場景來源：docs/adr/adr-037-http-message-signatures.md §3–§5；docs/design/api-spec.md §4.1
Feature: 驗證簽章請求

  Background:
    Given 簽章金鑰 "key-S" 的 scope 為 "orders:write"

  Scenario: 簽章請求通過驗證 — 結果不可快取
    When  Gateway 轉送 "key-S" 簽署的請求
    Then  驗證通過，valid 為 true
    And   回應的 cacheable 為 false

  Scenario Outline: 簽章涵蓋的請求資訊被竄改 — 拒絕
    When  Gateway 轉送 "key-S" 簽署的請求，但<欄位>被改過
    Then  驗證失敗，errorCode 為 "SIGNATURE_INVALID"，httpStatusHint 為 401

    Examples:
      | 欄位     |
      | 方法     |
      | 主機     |
      | 路徑     |
      | query    |
      | 內容類型 |

  Scenario: 內容被竄改 — 拒絕
    When  Gateway 轉送 "key-S" 簽署的請求，但內容被改過
    Then  驗證失敗，errorCode 為 "CONTENT_DIGEST_MISMATCH"，httpStatusHint 為 401

  Scenario Outline: 簽章時間超出容許範圍 — 拒絕
    When  Gateway 轉送 "key-S" 在現在 <秒> 秒簽署的請求
    Then  驗證失敗，errorCode 為 "SIGNATURE_INVALID"，httpStatusHint 為 401

    Examples:
      | 秒   |
      | -301 |
      | +61  |

  Scenario Outline: 簽章時間在容許邊界 — 通過
    When  Gateway 轉送 "key-S" 在現在 <秒> 秒簽署的請求
    Then  驗證通過，valid 為 true

    Examples:
      | 秒   |
      | -300 |
      | +60  |

  Scenario: 同一簽章重送 — 拒絕
    Given Gateway 轉送過 "key-S" 簽署的請求
    When  Gateway 原樣再送一次
    Then  驗證失敗，errorCode 為 "SIGNATURE_REPLAYED"，httpStatusHint 為 401

  Scenario: keyid 不存在 — 拒絕
    When  Gateway 轉送以不存在的 keyid 簽署的請求
    Then  驗證失敗，errorCode 為 "SIGNATURE_INVALID"，httpStatusHint 為 401

  Scenario: Bearer 金鑰走簽章路徑 — 拒絕
    Given Bearer 金鑰 "key-B" 的 scope 為 "orders:write"
    When  Gateway 轉送 keyid 指向 "key-B" 的簽章請求
    Then  驗證失敗，errorCode 為 "SIGNATURE_INVALID"，httpStatusHint 為 401

  Scenario: 簽章金鑰撤銷後 — 拒絕
    Given 簽章金鑰 "key-S" 已撤銷
    When  Gateway 轉送 "key-S" 簽署的請求
    Then  驗證失敗，errorCode 為 "KEY_REVOKED"，httpStatusHint 為 401

  Scenario: 寬限期內的舊簽章金鑰 — 仍可驗證
    Given 簽章金鑰 "key-S" 輪替中
    When  Gateway 轉送 "key-S" 簽署的請求
    Then  驗證通過，valid 為 true

  Scenario: 來源 IP 不在白名單 — 拒絕
    Given "key-S" 的 IP 白名單為 ["198.51.100.0/24"]
    When  Gateway 轉送 "key-S" 簽署的請求
    Then  驗證失敗，errorCode 為 "IP_NOT_ALLOWED"，httpStatusHint 為 403

  Scenario: 簽章金鑰沒有要求的 scope — 拒絕
    When  Gateway 轉送 "key-S" 簽署的請求，requestedScope "payments:read"
    Then  驗證失敗，errorCode 為 "SCOPE_INSUFFICIENT"，httpStatusHint 為 403

  Scenario: 大量無效簽章 — 不觸發自動鎖定
    Given 偵測規則 "high-failure-rate" 為啟用狀態：metric AUTH_FAILURE_RATE, window 5min, operator GT, threshold 50%, action Lock
    When  Gateway 轉送 50 個冒用 "key-S" 的無效簽章
    And   Detection Engine 評估規則
    Then  不建立 SecurityAlert，不執行任何 action
    And   Gateway 轉送 "key-S" 簽署的請求仍通過驗證

  Scenario: 簽章金鑰與 Gateway 的環境不同 — 拒絕
    When  Sandbox 環境的 Gateway 轉送 "key-S" 簽署的請求
    Then  驗證失敗，errorCode 為 "ENVIRONMENT_MISMATCH"，httpStatusHint 為 403
