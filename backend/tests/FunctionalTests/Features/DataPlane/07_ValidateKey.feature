# 場景來源：docs/design/api-spec.md §4.1「POST /api/internal/v1/validate-key — 金鑰驗證」
# 產出授權：docs/adr/adr-030-discovery-freeze-scoped-lift.md（Data Plane 範圍化解除；
#           每條場景可指回 §4.1 的請求欄位表、成功回應欄位表或驗證失敗錯誤碼表某一列）
# 執行側：  docs/adr/adr-029-validation-funnel-execution-side.md（漏斗五層在系統內執行）
Feature: 金鑰驗證（Data Plane）

  # --- 通過全部五層 ---

  # rateLimitConfig 暫不列入本場景的回應斷言（2026-07-26 使用者裁決選項 b）：
  # AccessPolicy 聚合目前只有 Id/KeyId/TenantId/CreatedAt，沒有 rateLimitConfig 欄位，
  # 且其「系統預設值」在 detailed-design 與 api-spec 都只出現在範例 payload、無規格定義。
  # 依題 3 裁決第一刀只查 KeyLifecycle 側，AP 側欄位（rateLimitConfig／ipAllowlist）
  # 連同預設值裁定收攏至 Wave 9；屆時本場景的 Then 須補回該欄位（backlog 已登記）。
  Scenario: 成功驗證 Active 金鑰
    Given 金鑰 "key-A" 狀態為 Active
    And   "key-A" 的 scopes 為 ["orders:read", "orders:write"]
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證通過，valid 為 true
    And   回應包含 keyId、tenantId、consumerId、environment、scopes

  Scenario: Rotating 金鑰在寬限期內仍可驗證
    Given 金鑰 "key-A" 狀態為 Rotating
    And   "key-A" 的 scopes 為 ["orders:read"]
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證通過，valid 為 true

  # --- Layer 1: 格式檢查 ---

  Scenario: 金鑰格式不合法 — 拒絕驗證
    Given 一個前綴不合法的金鑰字串
    When  Gateway 以該金鑰字串、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "KEY_FORMAT_INVALID"，httpStatusHint 為 401

  @ignore
  Scenario: 金鑰 checksum 不合法 — 拒絕驗證
    Given 一個 checksum 不合法的金鑰字串
    When  Gateway 以該金鑰字串、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "KEY_FORMAT_INVALID"，httpStatusHint 為 401

  # --- Layer 2: 狀態檢查 ---

  @ignore
  Scenario: 金鑰已暫停 — 拒絕驗證
    Given 金鑰 "key-A" 狀態為 Suspended
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "KEY_INACTIVE"，httpStatusHint 為 401

  @ignore
  Scenario: 金鑰已過期 — 拒絕驗證
    Given 金鑰 "key-A" 狀態為 Expired
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "KEY_EXPIRED"，httpStatusHint 為 401

  @ignore
  Scenario: 金鑰已撤銷 — 拒絕驗證
    Given 金鑰 "key-A" 狀態為 Revoked
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "KEY_REVOKED"，httpStatusHint 為 401

  # 以下兩條：到期掃描尚未處理時，正確性由日期判斷承擔，不依賴 job 時效。
  @ignore
  Scenario: 金鑰已過 expiresAt 但尚未被到期掃描處理 — 拒絕驗證
    Given 金鑰 "key-A" 狀態為 Active
    And   當前時間已超過 "key-A" 的 expiresAt
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "KEY_EXPIRED"，httpStatusHint 為 401

  @ignore
  Scenario: Rotating 金鑰已超過寬限期但尚未被掃描處理 — 拒絕驗證
    Given 金鑰 "key-A" 狀態為 Rotating
    And   當前時間已超過 "key-A" 的 graceDeadline
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "KEY_REVOKED"，httpStatusHint 為 401

  # --- Layer 4: 雜湊驗證 ---

  @ignore
  Scenario: 金鑰雜湊不匹配 — 拒絕驗證且不區分不存在與錯誤
    Given 金鑰 "key-A" 狀態為 Active
    When  Gateway 以格式合法但雜湊不匹配的金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "KEY_NOT_FOUND"，httpStatusHint 為 401

  # --- Layer 5: 權限檢查 ---

  @ignore
  Scenario: Scope 不涵蓋請求的 Endpoint — 拒絕驗證
    Given 金鑰 "key-A" 狀態為 Active
    And   "key-A" 的 scopes 為 ["orders:read"]
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:write" 呼叫驗證
    Then  驗證失敗，errorCode 為 "SCOPE_INSUFFICIENT"，httpStatusHint 為 403

  # --- 呼叫者授權（端點層；回應為 RFC 9457，非扁平 body） ---

  @ignore
  Scenario: 非 System 角色呼叫驗證 — 拒絕
    Given 金鑰 "key-A" 狀態為 Active
    When  非 System 角色以 "key-A" 的完整金鑰、來源 IP "203.0.113.42"、requestedScope "orders:read" 呼叫驗證
    Then  呼叫被拒絕，回應為 403 FORBIDDEN

  # --- Layer 3: IP 檢查（Wave 9 — 需 AccessPolicy 側 ipAllowlist） ---
  #
  # 置於檔尾而非漏斗層序位置：佇列的「下一個」由 .feature 行號決定
  # （tasks/bdd-progress.md「如何找到下一個場景」），而本條依 2026-07-26 題 3 裁決
  # 留待第二刀——第一刀只查 KeyLifecycle 側欄位，漏斗第 3 層先走「無白名單即放行」。
  # 實作順序因此與漏斗層序脫鉤，屬刻意安排。

  @ignore
  Scenario: 來源 IP 不在白名單 — 拒絕驗證
    Given 金鑰 "key-A" 狀態為 Active
    And   "key-A" 的 IP 白名單為 ["203.0.113.42"]
    When  Gateway 以 "key-A" 的完整金鑰、來源 IP "198.51.100.7"、requestedScope "orders:read" 呼叫驗證
    Then  驗證失敗，errorCode 為 "IP_NOT_ALLOWED"，httpStatusHint 為 403
