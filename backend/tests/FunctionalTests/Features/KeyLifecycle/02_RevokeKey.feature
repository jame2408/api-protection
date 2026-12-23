Feature: 撤銷金鑰

  Scenario: 從 Active 狀態撤銷
    Given 金鑰 "key-A" 狀態為 Active
    When  操作者撤銷 "key-A"，原因為「不再使用」
    Then  "key-A" 狀態變為 Revoked
    And   系統產生 KeyRevoked 事件，previousStatus 為 Active
    And   觸發主動快取失效

  Scenario: 從 Rotating 狀態撤銷 — 同時清除輪替關聯
    Given 金鑰 "key-A" 狀態為 Rotating，successorKeyId 為 "key-B"
    When  操作者撤銷 "key-A"，原因為「安全疑慮」
    Then  "key-A" 狀態變為 Revoked
    And   清除 "key-A" 與 "key-B" 之間的 successorKeyId / predecessorKeyId 關聯
    And   系統產生 KeyRevoked 事件，previousStatus 為 Rotating
    And   觸發主動快取失效

  Scenario: 從 Locked 狀態撤銷
    Given 金鑰 "key-A" 狀態為 Locked
    When  Security Admin 撤銷 "key-A"，原因為「確認遭入侵」
    Then  "key-A" 狀態變為 Revoked
    And   系統產生 KeyRevoked 事件，previousStatus 為 Locked
    And   觸發主動快取失效

  Scenario: 從 Suspended 狀態撤銷
    Given 金鑰 "key-A" 狀態為 Suspended
    When  操作者撤銷 "key-A"，原因為「永久停用」
    Then  "key-A" 狀態變為 Revoked
    And   系統產生 KeyRevoked 事件，previousStatus 為 Suspended
    And   觸發主動快取失效

  Scenario: 金鑰已在終態 — 拒絕撤銷
    Given 金鑰 "key-A" 狀態為 Expired
    When  操作者撤銷 "key-A"，原因為「補撤銷」
    Then  撤銷失敗，錯誤原因為「金鑰已在終態，無法撤銷」

  Scenario: 未提供撤銷原因 — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    When  操作者撤銷 "key-A"，未提供原因
    Then  撤銷失敗，錯誤原因為「必須提供撤銷原因」

  Scenario: Secret Scanner 偵測到金鑰洩漏 — 批次自動撤銷
    Given 金鑰 "key-A"（prefix "pk_live_abc"）狀態為 Active
    And   Secret Scanner 在公開儲存庫偵測到 prefix "pk_live_abc"
    When  Secret Scanner 對所有符合該 prefix 的非終態金鑰發出撤銷命令
    Then  "key-A" 狀態變為 Revoked
    And   系統產生 KeyRevoked 事件，reason 為 "Key leaked in public repository"
    And   系統通知 Security Admin 和 Consumer
    And   觸發主動快取失效

  Scenario: Secret Scanner 提供完整金鑰 — 只撤銷那一把
    Given 金鑰 "key-A" 狀態為 Active
    And   金鑰 "key-B" 狀態為 Active
    When  Secret Scanner 以 "key-A" 的完整金鑰發出撤銷命令
    Then  "key-A" 狀態變為 Revoked
    And   "key-B" 的狀態仍為 Active

  Scenario: 洩漏的 prefix 命中多個租戶 — 不撤銷任何金鑰
    Given 租戶 "tenant-A" 的金鑰 "key-A"（prefix "pk_live_abc"）狀態為 Active
    And   租戶 "tenant-B" 的金鑰 "key-B"（prefix "pk_live_abc"）狀態為 Active
    And   Secret Scanner 在公開儲存庫偵測到 prefix "pk_live_abc"
    When  Secret Scanner 對所有符合該 prefix 的非終態金鑰發出撤銷命令
    Then  撤銷失敗，錯誤原因為「洩漏的前綴命中多個租戶」
    And   "key-A" 的狀態仍為 Active
    And   "key-B" 的狀態仍為 Active
    And   系統以 Critical 等級通知 Security Admin 前綴 "pk_live_abc" 命中多個租戶

  Scenario: 同前綴的另一租戶金鑰已撤銷 — 仍判為歧義，不撤銷
    Given 租戶 "tenant-A" 的金鑰 "key-A"（prefix "pk_live_def"）狀態為 Active
    And   租戶 "tenant-B" 的金鑰 "key-B"（prefix "pk_live_def"）狀態為 Revoked
    And   Secret Scanner 在公開儲存庫偵測到 prefix "pk_live_def"
    When  Secret Scanner 對所有符合該 prefix 的非終態金鑰發出撤銷命令
    Then  撤銷失敗，錯誤原因為「洩漏的前綴命中多個租戶」
    And   "key-A" 的狀態仍為 Active
    And   系統以 Critical 等級通知 Security Admin 前綴 "pk_live_def" 命中多個租戶
