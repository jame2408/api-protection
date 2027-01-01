# 場景來源：docs/adr/adr-062-ai-agents-act-for-a-person-within-limits.md
@agents
Feature: AI 代理人代表人操作

  # --- 查詢 ---

  Scenario: AI 代表租戶管理員查詢金鑰列表 — 成功
    Given 金鑰 "key-A" 狀態為 Active
    And   操作者為代表租戶 "tenant-A" 的 TenantAdmin 的 AI
    When  AI 查詢租戶 "tenant-A" 的金鑰列表
    Then  查詢成功，列表包含 "key-A"
