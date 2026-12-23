# 場景來源：docs/adr/adr-037-http-message-signatures.md §1、§2
Feature: 簽章金鑰

  Background:
    Given 租戶 "tenant-A" 有 Consumer "consumer-1" 可建立金鑰
    And   scope "orders:read" 不需要簽章
    And   scope "pii:read" 需要簽章

  # --- 建立 ---

  @ignore
  Scenario: 以公鑰建立簽章金鑰 — 系統只保存公鑰
    When  "consumer-1" 以新公鑰建立金鑰 "key-S"，scope 為 "pii:read"
    Then  回應為簽章金鑰，含 thumbprint 與演算法，不含 rawKey
    And   "key-S" 只保存公鑰，沒有雜湊與前綴
    And   "key-S" 的 KeyCreated 事件記錄憑證類型與 thumbprint

  @ignore
  Scenario: 需要簽章的 scope — 不能建立 Bearer 金鑰
    When  "consumer-1" 指定 Bearer 建立金鑰，scope 為 "pii:read"
    Then  回應為錯誤 422 SIGNATURE_REQUIRED_BY_SCOPE

  @ignore
  Scenario Outline: 公鑰不合格 — 拒絕建立且不回傳輸入內容
    When  "consumer-1" 以<公鑰>建立簽章金鑰
    Then  回應為錯誤 400 VALIDATION_ERROR:public_key_invalid
    And   回應不含送出的公鑰欄位內容

    Examples:
      | 公鑰         |
      | 空值         |
      | 私鑰         |
      | P-384 公鑰   |
      | 壓縮點公鑰   |
      | 非 PEM 字串  |

  @ignore
  Scenario: 公鑰已登記 — 拒絕建立
    Given 簽章金鑰 "key-S" 的 scope 為 "pii:read"
    When  "consumer-1" 以 "key-S" 的公鑰建立另一把金鑰
    Then  回應為錯誤 409 PUBLIC_KEY_ALREADY_REGISTERED

  # --- 輪替 ---

  @ignore
  Scenario: 以新公鑰輪替簽章金鑰
    Given 簽章金鑰 "key-S" 的 scope 為 "pii:read"
    When  操作者以新公鑰輪替 "key-S"
    Then  新金鑰為簽章金鑰，thumbprint 為新公鑰的，不含 rawKey
    And   "key-S" 進入寬限期

  @ignore
  Scenario Outline: 輪替簽章金鑰沒有換公鑰 — 拒絕
    Given 簽章金鑰 "key-S" 的 scope 為 "pii:read"
    When  操作者輪替 "key-S"，公鑰為<公鑰>
    Then  回應為錯誤 <status> <code>

    Examples:
      | 公鑰     | status | code                                |
      | 未附     | 400    | VALIDATION_ERROR:public_key_invalid |
      | 原公鑰   | 409    | PUBLIC_KEY_ALREADY_REGISTERED       |

  @ignore
  Scenario: 持有需簽章 scope 的 Bearer 金鑰 — 不能輪替出另一把 Bearer 金鑰
    Given Bearer 金鑰 "key-B" 的 scope 為 "pii:read"
    When  操作者輪替 "key-B"，公鑰為未附
    Then  回應為錯誤 422 SIGNATURE_REQUIRED_BY_SCOPE

  # --- scope 強制 ---

  @ignore
  Scenario Outline: 核可團隊 scope — 預設需要簽章
    Given scope "team:read" 待核可
    And   操作者為 Platform Admin
    When  操作者核可 scope "team:read"，簽章要求為<指定>
    Then  scope "team:read" 的簽章要求為<結果>

    Examples:
      | 指定   | 結果   |
      | 未指定 | 需要   |
      | 不需要 | 不需要 |

  @ignore
  Scenario: 開啟 scope 的簽章要求 — 有 Bearer 金鑰受影響時須確認
    Given Bearer 金鑰 "key-B" 的 scope 為 "orders:read"
    And   操作者為 Platform Admin
    When  操作者要求 scope "orders:read" 需要簽章
    Then  回應為錯誤 409 SCOPE_IN_USE
    And   回應指出受影響 1 把金鑰、1 個租戶
    And   scope "orders:read" 的簽章要求為不需要
    When  操作者確認要求 scope "orders:read" 需要簽章
    Then  scope "orders:read" 的簽章要求為需要
    And   系統記錄 scope "orders:read" 的簽章要求變更

  @ignore
  Scenario: 事後開啟簽章要求 — 既有 Bearer 金鑰立即不能使用
    Given Bearer 金鑰 "key-B" 的 scope 為 "orders:read"
    And   scope "orders:read" 需要簽章
    When  Gateway 以 "key-B" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "SIGNATURE_REQUIRED"，httpStatusHint 為 401
