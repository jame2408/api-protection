# 場景來源：docs/design/api-spec.md §3.5；docs/adr/adr-046-audit-retention.md
Feature: 審計記錄不可變性

  Scenario: 寫入後不可修改
    Given AuditEntry "entry-1" 已寫入
    When  任何操作嘗試修改 "entry-1" 的內容
    Then  操作被拒絕，錯誤原因為「審計記錄不可修改」

  Scenario: 寫入後不可刪除
    Given AuditEntry "entry-1" 已寫入
    When  任何操作嘗試刪除 "entry-1"
    Then  操作被拒絕，錯誤原因為「審計記錄不可刪除」
