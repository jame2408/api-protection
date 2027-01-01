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
