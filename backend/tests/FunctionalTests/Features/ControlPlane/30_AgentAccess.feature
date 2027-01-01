# 場景來源：docs/adr/adr-062-ai-agents-act-for-a-person-within-limits.md
@agents
Feature: AI 代理人代表人操作

  # --- 查詢 ---

  Scenario: AI 代表租戶管理員查詢金鑰列表 — 成功
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI 查詢租戶 "tenant-A" 的金鑰列表
    Then  查詢成功，列表包含 "key-A"

  # --- 沒有開放的操作 ---

  Scenario: AI 呼叫沒有開放的端點 — 403 AGENT_NOT_ALLOWED
    Given 操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI 查詢租戶 "tenant-A" 的稽核紀錄
    Then  回應為錯誤 403 AGENT_NOT_ALLOWED

  Scenario Outline: AI 代表平台管理員或資安管理員 — 403 AGENT_NOT_ALLOWED
    Given 操作者為代表 "<角色>" 的 AI
    When  AI 查詢 Scope 清單
    Then  回應為錯誤 403 AGENT_NOT_ALLOWED

    Examples:
      | 角色          |
      | PlatformAdmin |
      | SecurityAdmin |

  # --- 沒有登記的 client ---

  Scenario: 啟用後，人員權杖來自未登記的 client — 401
    Given 操作者為以未登記的 client "unknown-tool" 取得權杖的 TenantAdmin
    When  操作者查詢租戶 "tenant-A" 的金鑰列表
    Then  呼叫被拒絕，回應為 401 UNAUTHORIZED

  # --- 建立金鑰 ---

  Scenario: AI 建立 Sandbox 簽章金鑰 — 成功，稽核同時記錄本人與 AI
    Given 租戶 "tenant-A" 狀態為 Active
    And   Consumer "consumer-1" 屬於 "tenant-A"
    And   Scopes "orders:read", "orders:write" 已在 Scope Registry 註冊
    And   操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI 為 "consumer-1" 建立 "Sandbox" 的 "Signature" 金鑰
    Then  金鑰建立成功
    And   稽核紀錄的操作者是 "tenant-admin-1"，AI 是 "ai-assistant"

  Scenario: AI 建立 Production 金鑰 — 403 AGENT_SANDBOX_ONLY，沒有建立金鑰
    Given 租戶 "tenant-A" 狀態為 Active
    And   Consumer "consumer-1" 屬於 "tenant-A"
    And   Scopes "orders:read", "orders:write" 已在 Scope Registry 註冊
    And   操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI 為 "consumer-1" 建立 "Production" 的 "Signature" 金鑰
    Then  回應為錯誤 403 AGENT_SANDBOX_ONLY
    And   沒有建立金鑰，也沒有留下其他資料

  Scenario Outline: AI 建立 Bearer 金鑰 — 403 AGENT_SIGNATURE_KEY_ONLY，沒有建立金鑰
    Given 租戶 "tenant-A" 狀態為 Active
    And   Consumer "consumer-1" 屬於 "tenant-A"
    And   Scopes "orders:read", "orders:write" 已在 Scope Registry 註冊
    And   操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI 為 "consumer-1" 建立 "Sandbox" 的 "<憑證類型>" 金鑰
    Then  回應為錯誤 403 AGENT_SIGNATURE_KEY_ONLY
    And   沒有建立金鑰，也沒有留下其他資料

    Examples: 省略類型且 scope 不需要簽章時，實際類型是 Bearer
      | 憑證類型 |
      | Bearer   |
      | 省略     |

  # --- 變更金鑰 ---

  Scenario Outline: AI 輪替、暫停、恢復、撤銷 Sandbox 金鑰 — 成功
    Given 租戶 "tenant-A" 有 "Sandbox" 的簽章金鑰 "key-S"，狀態為 "<原狀態>"
    And   操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI <操作> "key-S"
    Then  "key-S" 目前的狀態為 "<新狀態>"

    Examples:
      | 原狀態    | 操作 | 新狀態    |
      | Active    | 輪替 | Rotating  |
      | Active    | 暫停 | Suspended |
      | Suspended | 恢復 | Active    |
      | Active    | 撤銷 | Revoked   |

  Scenario Outline: AI 對 Production 金鑰做同樣操作 — 403 AGENT_SANDBOX_ONLY，狀態不變
    Given 租戶 "tenant-A" 有 "Production" 的簽章金鑰 "key-P"，狀態為 "<原狀態>"
    And   操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI <操作> "key-P"
    Then  回應為錯誤 403 AGENT_SANDBOX_ONLY
    And   "key-P" 目前的狀態為 "<原狀態>"

    Examples:
      | 原狀態    | 操作 |
      | Active    | 輪替 |
      | Active    | 暫停 |
      | Suspended | 恢復 |
      | Active    | 撤銷 |

  Scenario: AI 輪替 Sandbox 的 Bearer 金鑰 — 403 AGENT_SIGNATURE_KEY_ONLY
    Given 租戶 "tenant-A" 有 Sandbox 的 Bearer 金鑰 "key-B"
    And   操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI 輪替 "key-B"
    Then  回應為錯誤 403 AGENT_SIGNATURE_KEY_ONLY
    And   "key-B" 目前的狀態為 "Active"

  # --- 呼叫額度 ---

  @agent-rate-limit
  Scenario: AI 用完自己的呼叫額度 — AI 回 429，本人仍可操作
    Given 操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    And   AI 已用完自己的呼叫額度
    When  AI 查詢 Scope 清單
    Then  回應為錯誤 429 RATE_LIMITED
    And   本人用自己的工具查詢 Scope 清單仍成功

  # --- 登出 ---

  Scenario: 本人被強制登出 — 代表本人的 AI 權杖同樣失效
    Given 操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    And   安全管理員已強制登出本人
    When  AI 查詢 Scope 清單
    Then  回應為錯誤 401 TOKEN_REVOKED
