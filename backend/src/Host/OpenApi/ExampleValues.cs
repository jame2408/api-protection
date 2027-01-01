using System.Text.Json.Nodes;
using ApiKeyManagement.KeyLifecycle.Signatures;

namespace ApiKeyManagement.Api.OpenApi;

/// <summary>
/// The values the examples of the API documents are composed from. A key is
/// <c>{operationId}.{property}</c>, <c>{schema}.{property}</c> or <c>{property}</c>, looked up in that
/// order; null leaves a request field out and answers <c>null</c> in a response. Credentials are
/// placeholders in angle brackets, addresses are documentation ranges (RFC 5737) and times are fixed,
/// so that generating twice gives the same file. Keys are signature keys of Sandbox, the recommended
/// way (ADR-037); Bearer appears only in the named <c>bearer</c> examples.
/// </summary>
internal static class ExampleValues
{
    private const string KeyId = "11111111-1111-4111-8111-111111111111";
    private const string OtherKeyId = "22222222-2222-4222-8222-222222222222";
    private const string PolicyId = "33333333-3333-4333-8333-333333333333";
    private const string GrantId = "44444444-4444-4444-8444-444444444444";
    private const string TeamId = "55555555-5555-4555-8555-555555555555";
    private const string OtherTeamId = "66666666-6666-4666-8666-666666666666";
    private const string AlertId = "77777777-7777-4777-8777-777777777777";
    private const string RuleId = "88888888-8888-4888-8888-888888888888";
    private const string EventId = "99999999-9999-4999-8999-999999999999";

    private const string Now = "2027-01-01T08:00:00Z";
    private const string Later = "2027-01-02T08:00:00Z";
    private const string Expiry = "2027-03-31T00:00:00Z";

    private const string Tenant = "tenant-example";
    private const string Consumer = "consumer-example";
    private const string User = "user-example";
    private const string Scope = "orders:read";
    private const string SourceAddress = "192.0.2.10";
    private const string AllowedRange = "192.0.2.0/24";

    public static bool TryFind(string operation, string? schema, string property, out JsonNode? value)
        => Values.TryGetValue($"{operation}.{property}", out value)
           || (schema is not null && Values.TryGetValue($"{schema}.{property}", out value))
           || Values.TryGetValue(property, out value);

    private static JsonObject Rule(string type, int threshold, int windowMinutes) => new()
    {
        ["type"] = type,
        ["enabled"] = true,
        ["threshold"] = threshold,
        ["windowMinutes"] = windowMinutes,
    };

    // 告警設定整份取代，五種類型各一條。
    private static JsonArray AlertRules() =>
    [
        Rule("KEY_GUESSING", 20, 5),
        Rule("TOKEN_FORGERY", 10, 5),
        Rule("CROSS_TENANT_ATTEMPT", 5, 10),
        Rule("REVOKED_KEY_USED", 1, 10),
        Rule("REVOKED_TOKEN_USED", 1, 10),
    ];

    private static readonly Dictionary<string, JsonNode?> Values = new(StringComparer.Ordinal)
    {
        // 識別碼
        ["tenantId"] = Tenant,
        ["consumerId"] = Consumer,
        ["keyId"] = KeyId,
        ["policyId"] = PolicyId,
        ["grantId"] = GrantId,
        // 自己團隊的 scope 不需授權：照抄請求時不能帶一個不存在的授權。
        ["CreateApiKeyRequest.grantId"] = null,
        ["RotateKeyRequest.grantId"] = null,
        ["KeyDetailView.grantId"] = null,
        ["KeySummaryView.grantId"] = null,
        ["TenantKeySummaryView.grantId"] = null,
        ["teamId"] = TeamId,
        ["TeamView.teamId"] = OtherTeamId,
        ["providerTeamId"] = TeamId,
        ["consumerTeamId"] = OtherTeamId,
        ["ownerTeamId"] = TeamId,
        ["alertId"] = AlertId,
        ["ruleId"] = RuleId,
        ["LockKeyRequest.ruleId"] = "brute-force-detection",
        ["eventId"] = EventId,
        ["correlationId"] = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa",
        ["exportId"] = "exp_bbbbbbbbbbbb4bbb8bbbbbbbbbbbbbbb",
        ["requestId"] = "req-0001",
        ["ownerTenantId"] = Tenant,
        ["targetTenantId"] = null,

        // 名稱與文字
        ["name"] = "orders-service",
        ["ConsumerView.name"] = "訂單系統",
        ["RegisterConsumerRequest.name"] = "訂單系統",
        ["RegisterConsumerResponse.name"] = "訂單系統",
        ["UpdateConsumerRequest.name"] = "訂單系統",
        ["UpdateConsumerResponse.name"] = "訂單系統",
        ["CreateTenantRequest.name"] = "零售事業群",
        ["CreateTenantResponse.name"] = "零售事業群",
        ["TenantView.name"] = "零售事業群",
        ["SuspendTenantResponse.name"] = "零售事業群",
        ["ReactivateTenantResponse.name"] = "零售事業群",
        ["RegisterTeamRequest.name"] = "訂單團隊",
        ["TeamView.name"] = "訂單團隊",
        ["RegisterScopeRequest.name"] = Scope,
        ["ScopeOwnerResponse.name"] = Scope,
        ["ScopeView.name"] = Scope,
        ["TeamScope.name"] = Scope,
        ["ScopeRegistrationView.name"] = Scope,
        ["SignatureRequirementView.name"] = Scope,
        ["CreateDetectionRuleRequest.name"] = "請求量暴增",
        ["DetectionRuleView.name"] = "請求量暴增",
        ["ToggleDetectionRuleResponse.name"] = "請求量暴增",
        ["AuditActorView.name"] = "王小明",
        ["agent"] = "ai-assistant",
        ["ruleName"] = "認證失敗過多",
        ["providerTeamName"] = "商品團隊",
        ["consumerTeamName"] = "訂單團隊",
        ["ownerTeamName"] = "商品團隊",
        ["description"] = "處理訂單的後端服務",
        ["justification"] = "訂單頁需要顯示商品資料",
        ["reason"] = "不再使用",
        ["RejectAccessGrant.reason"] = "理由不足",
        ["RejectAccessGrantAmendment.reason"] = "理由不足",
        ["resolution"] = "已確認為預期的批次作業",
        ["decisionReason"] = null,
        ["RevokeAccessGrant.decisionReason"] = "不再使用",
        ["RejectAccessGrant.decisionReason"] = "理由不足",
        ["failureReason"] = null,

        // 人與身分
        ["id"] = User,
        ["subject"] = User,
        ["adminSubjects"] = new JsonArray(User),
        ["revokedBy"] = User,
        ["suspendedBy"] = User,
        ["resumedBy"] = User,
        ["unlockedBy"] = User,
        ["updatedBy"] = User,
        ["isAdmin"] = true,

        // 時間
        ["createdAt"] = Now,
        ["updatedAt"] = Now,
        ["detectedAt"] = Now,
        ["occurredAt"] = Now,
        ["lockedAt"] = Now,
        ["firstSeenAt"] = Now,
        ["lastSeenAt"] = Now,
        ["raisedAt"] = Now,
        ["revokedBefore"] = Now,
        ["lastUsedAt"] = Now,
        ["estimatedCompletionAt"] = "2027-01-01T08:01:00Z",
        ["expiresAt"] = Expiry,
        ["timeFrom"] = "2026-12-01T00:00:00Z",
        ["timeTo"] = "2026-12-31T23:59:59Z",
        ["graceDeadline"] = null,
        ["RotateKeyResponseOldKeyInfo.graceDeadline"] = Later,
        ["lastNotifiedAt"] = null,

        // 金鑰與憑證
        ["environment"] = "Sandbox",
        ["scopes"] = new JsonArray(Scope),
        ["pendingScopes"] = null,
        ["AmendAccessGrant.pendingScopes"] = new JsonArray(Scope, "orders:write"),
        ["AccessGrantWorkflowScopesRequest.scopes"] = new JsonArray(Scope, "orders:write"),
        ["requestedScope"] = Scope,
        ["credentialType"] = "Signature",
        ["publicKey"] = "-----BEGIN PUBLIC KEY-----\n<BASE64_P384_PUBLIC_KEY>\n-----END PUBLIC KEY-----\n",
        ["publicKeyThumbprint"] = "<PUBLIC_KEY_THUMBPRINT>",
        ["algorithm"] = SignaturePublicKey.Algorithm,
        ["keyPrefix"] = null,
        ["truncatedKey"] = null,
        ["rawKey"] = null,
        // Bearer 金鑰沒有公鑰；明文只在建立時回一次。
        ["CreateApiKey:bearer.credentialType"] = "Bearer",
        ["CreateApiKey:bearer.publicKey"] = null,
        ["CreateApiKey:bearer.publicKeyThumbprint"] = null,
        ["CreateApiKey:bearer.algorithm"] = null,
        ["CreateApiKey:bearer.keyPrefix"] = "<KEY_PREFIX>",
        ["CreateApiKey:bearer.truncatedKey"] = "...<末四碼>",
        ["CreateApiKey:bearer.rawKey"] = "<API_KEY：只在這次回應出現>",
        ["apiKey"] = "<API_KEY>",
        ["RevokeLeakedKeysRequest.apiKey"] = "<LEAKED_API_KEY>",
        ["prefix"] = null,
        ["lifecycleStatus"] = "Active",
        ["RevokeKey.lifecycleStatus"] = "Revoked",
        ["SuspendKey.lifecycleStatus"] = "Suspended",
        ["RevokedKeySummary.lifecycleStatus"] = "Revoked",
        ["RotateKeyResponseOldKeyInfo.lifecycleStatus"] = "Rotating",
        ["previousStatus"] = "Active",
        ["suspendedBySecurity"] = false,
        ["successorKeyId"] = null,
        ["RotateKeyResponseOldKeyInfo.successorKeyId"] = OtherKeyId,
        ["predecessorKeyId"] = null,
        ["RotateKeyResponseNewKeyInfo.predecessorKeyId"] = KeyId,
        ["RotateKeyResponseNewKeyInfo.keyId"] = OtherKeyId,
        ["pairedKeyId"] = null,
        ["includeRotationPair"] = false,
        ["gracePeriod"] = "PT24H",
        ["production"] = 180,
        ["sandbox"] = 90,

        // 存取政策與驗證
        ["ipAllowlist"] = new JsonArray(AllowedRange),
        ["quotaLimit"] = 10000,
        ["quotaPeriod"] = "PT1H",
        ["rateLimit"] = 100,
        ["burstLimit"] = 150,
        ["sourceIp"] = SourceAddress,
        ["valid"] = true,
        // 通過的範例是簽章請求的判定：不可快取。
        ["cacheable"] = false,
        ["ValidateKeyFailureResponse.valid"] = false,
        ["ValidateKeyFailureResponse.errorCode"] = "SCOPE_INSUFFICIENT",
        ["httpStatusHint"] = 403,
        ["ValidateKeySignatureRequest.method"] = "POST",
        ["authority"] = "api.example.com",
        ["path"] = "/orders",
        ["query"] = "?dryRun=true",
        ["contentType"] = "application/json",
        ["contentDigest"] = "sha-256=:<BASE64_SHA256_OF_BODY>:",
        ["bodySha256"] = "<BASE64_SHA256_OF_BODY>",
        ["signatureInput"] = "sig1=(\"@method\" \"@authority\" \"@path\" \"@query\" \"content-digest\" \"content-type\")"
                             + ";created=1798790400;nonce=\"<NONCE_22_到_128_字元>\";keyid=\"" + KeyId
                             + "\";tag=\"apikeymgmt-v1\"",
        ["ValidateKeySignatureRequest.signature"] = "sig1=:<BASE64_SIGNATURE>:",

        // 團隊、scope 與授權
        ["AccessGrantView.status"] = "Active",
        ["RequestAccess.status"] = "Requested",
        ["RejectAccessGrant.status"] = "Rejected",
        ["RevokeAccessGrant.status"] = "Revoked",
        ["RegisterScope.status"] = "Pending",
        ["isProviderAdmin"] = false,
        ["isConsumerAdmin"] = true,
        ["requiresSignature"] = false,
        ["SetScopeSignatureRequirement.requiresSignature"] = true,
        ["required"] = true,
        ["force"] = false,

        // 稽核與安全事件
        // snapshot 取有前後值的事件：它的結構是 oneOf[null, 任意]，null 過不了嚴格的驗證器。
        ["AuditEntryView.action"] = "CONSUMER_UPDATED",
        ["AuditEntryView.reason"] = null,
        ["resourceType"] = "Consumer",
        ["resourceId"] = Consumer,
        ["snapshotBefore"] = new JsonObject { ["name"] = "訂單服務" },
        ["snapshotAfter"] = new JsonObject { ["name"] = "訂單系統" },
        ["userAgent"] = "orders-service/1.0",
        ["format"] = "JSON",
        ["role"] = "TenantAdmin",
        ["method"] = "GET",
        ["route"] = "/api/v1/tenants/{tenantId}/keys",
        // 範例事件是 validate-key 拒絕金鑰：沒有登入者，路由是驗證端點。
        ["SecurityEventView.reason"] = "KEY_NOT_FOUND",
        ["SecurityEventView.subject"] = null,
        ["SecurityEventView.role"] = null,
        ["SecurityEventView.method"] = "POST",
        ["SecurityEventView.route"] = "/api/internal/v1/validate-key",
        ["SecurityEventView.userAgent"] = null,
        ["SecurityEventView.keyId"] = null,
        ["count"] = 12,

        // 偵測規則、警報與告警
        ["severity"] = "High",
        ["LockKeyRequest.reason"] = "短時間內認證失敗過多",
        ["evidence"] = new JsonObject { ["failedAttempts"] = 25 },
        ["AlertDetailsView.threshold"] = 10,
        ["actual"] = 25,
        ["window"] = "PT5M",
        ["operator"] = "GT",
        // 偵測規則用基線門檻：ThresholdView.baseline 的列舉不含 null，固定門檻的範例過不了嚴格的驗證器。
        ["ConditionView.metric"] = "REQUEST_RATE",
        ["RuleConditionInput.metric"] = "REQUEST_RATE",
        ["ThresholdInput.type"] = "baseline",
        ["ThresholdView.type"] = "baseline",
        ["value"] = null,
        ["multiplier"] = 3,
        ["baseline"] = "P95",
        ["CreateDetectionRuleRequest.action"] = "Notify",
        ["UpdateDetectionRuleRequest.action"] = "Notify",
        ["DetectionRuleView.action"] = "Notify",
        ["cooldown"] = "PT1H",
        ["isActive"] = true,
        ["target"] = SourceAddress,
        ["SecurityAlertView.threshold"] = 10,
        ["windowMinutes"] = 5,
        ["SecurityAlertView.resolution"] = null,
        ["acknowledgedBy"] = User,
        ["acknowledgedAt"] = Now,
        ["resolvedBy"] = User,
        ["resolvedAt"] = Now,
        ["SecurityAlertView.acknowledgedBy"] = null,
        ["SecurityAlertView.acknowledgedAt"] = null,
        ["SecurityAlertView.resolvedBy"] = null,
        ["SecurityAlertView.resolvedAt"] = null,
        ["AcknowledgeSecurityAlert.status"] = "Acknowledged",
        ["AcknowledgeSecurityAlert.acknowledgedBy"] = User,
        ["AcknowledgeSecurityAlert.acknowledgedAt"] = Now,
        ["ResolveSecurityAlert.status"] = "Resolved",
        ["ResolveSecurityAlert.resolvedBy"] = User,
        ["ResolveSecurityAlert.resolvedAt"] = Now,
        ["ResolveSecurityAlert.resolution"] = "已確認為預期的批次作業",
        ["AcknowledgeAlert.status"] = "Acknowledged",
        ["ResolveAlert.status"] = "Resolved",
        ["cooldownMinutes"] = 60,
        ["rules"] = AlertRules(),
        ["version"] = "1",

        // 租戶與平台設定
        ["SuspendTenant.status"] = "Suspended",
        ["previousPepperConfigured"] = true,
        ["keysNotOnCurrentPepper"] = 3,
        ["keys"] = 3,
        ["maxGracePeriodDays"] = 7,
        ["suspendedTenantBlocksKeys"] = true,
        ["securityEventRetentionDays"] = 365,
        ["managementRequestsPerMinute"] = 600,
        ["heavyOperationsPerMinute"] = 60,
        ["anonymousRequestsPerMinute"] = 300,
        ["maxKeyValidityDaysProduction"] = 180,
        ["maxKeyValidityDaysSandbox"] = 90,
        ["keyExpiryNoticeDays"] = 14,
        ["unusedKeyNoticeDays"] = 90,
        ["suspendUnusedKeys"] = false,
        ["auditRetentionDays"] = 2555,
        ["confirmAuditDeletion"] = null,

        // 分頁
        ["nextCursor"] = null,
        ["hasMore"] = false,
        ["totalCount"] = 1,

        // 錯誤回應（Problem）
        ["Problem.type"] = "https://api.example.com/errors/not-found",
        ["Problem.title"] = "Not Found",
        ["Problem.status"] = 404,
        ["Problem.errorCode"] = "NOT_FOUND",
        ["Problem.traceId"] = "<TRACE_ID>",
    };
}
