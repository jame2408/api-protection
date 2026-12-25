using System.Text.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit.RecordAuditEntry;

internal sealed record AuditEventRule(string Action)
{
    public Func<JsonElement, JsonNode?> Before { get; init; } = static _ => null;
    public Func<JsonElement, JsonNode?> After { get; init; } = static _ => null;
    public bool HasReason { get; init; }

    /// <summary>
    /// Set when the audited resource is not the aggregate that raised the event but the one the
    /// payload names: monitoring events (an alert, about a key) and scope events (a team, about a
    /// scope).
    /// </summary>
    public (string Type, string IdProperty)? PayloadResource { get; init; }
}

/// <summary>The single event type → extraction mapping (audit-compliance.md §3.2).</summary>
internal static class AuditEventRules
{
    // 白名單而非整包複製：事件日後多了欄位（例如 hash）也不會流進稽核紀錄。
    private static readonly string[] KeyAttributes =
    [
        "keyId", "consumerId", "tenantId", "name", "environment", "scopes", "keyPrefix", "expiresAt", "policyId",
        "grantId", "credentialType", "publicKeyThumbprint"
    ];

    private static readonly string[] TeamAttributes = ["teamId", "tenantId", "name", "consumerId", "adminSubjects"];

    private static readonly string[] GrantAttributes =
        ["grantId", "providerTeamId", "consumerTeamId", "scopes", "justification"];

    private static readonly string[] PolicyAttributes = ["policyId", "keyId", "ipAllowlist", "rateLimitConfig"];

    private static readonly string[] ConsumerAttributes = ["consumerId", "tenantId", "name", "description"];

    private static readonly string[] SettingAttributes =
    [
        "maxGracePeriodDays", "suspendedTenantBlocksKeys", "securityEventRetentionDays",
        "managementRequestsPerMinute", "heavyOperationsPerMinute", "anonymousRequestsPerMinute",
        "maxKeyValidityDaysProduction", "maxKeyValidityDaysSandbox", "keyExpiryNoticeDays", "unusedKeyNoticeDays",
        "suspendUnusedKeys", "auditRetentionDays"
    ];

    private static readonly string[] AlertSettingAttributes = ["cooldownMinutes", "rules"];

    private static readonly (string, string) Scope = ("Scope", "scope");

    /// <summary>Events that are deliberately not part of the audit trail.</summary>
    public static readonly IReadOnlySet<string> NotAudited =
        new HashSet<string>(StringComparer.Ordinal) { "KeyLeakNotificationRequested" };

    public static readonly IReadOnlyDictionary<string, AuditEventRule> ByEventType =
        new Dictionary<string, AuditEventRule>(StringComparer.Ordinal)
        {
            ["KeyCreated"] = new(AuditActions.KeyCreated) { After = payload => Pick(payload, KeyAttributes) },
            ["KeyRotationInitiated"] = new(AuditActions.KeyRotationInitiated)
            {
                Before = _ => Status("Active"),
                After = payload => new JsonObject
                {
                    ["status"] = "Rotating",
                    ["successorKeyId"] = Copy(payload.GetProperty("newKeyId")),
                },
            },
            // 暫停中的輪替讓前後狀態不固定；沒有這個欄位的是升級前寫入的事件。
            ["KeyGracePeriodExpired"] = new(AuditActions.KeyGracePeriodExpired)
            {
                Before = payload => Status(StringOr(payload, "previousStatus", "Rotating")),
                After = _ => Status("Revoked"),
            },
            ["KeyRevoked"] = FromPreviousStatus(AuditActions.KeyRevoked, "Revoked") with { HasReason = true },
            ["KeyExpired"] = FromPreviousStatus(AuditActions.KeyExpired, "Expired"),
            ["KeyLocked"] = Transition(AuditActions.KeyLocked, "Active", "Locked") with { HasReason = true },
            ["KeyUnlocked"] = Transition(AuditActions.KeyUnlocked, "Locked", "Active"),
            ["KeySuspended"] = new(AuditActions.KeySuspended)
            {
                Before = payload => Status(StringOr(payload, "previousStatus", "Active")),
                After = Suspension,
                HasReason = true,
            },
            ["KeyResumed"] = new(AuditActions.KeyResumed)
            {
                Before = _ => Status("Suspended"),
                After = payload => Status(StringOr(payload, "status", "Active")),
            },
            ["PolicyCreated"] = new(AuditActions.PolicyCreated)
            {
                After = payload => Pick(payload, PolicyAttributes),
            },
            ["PolicyUpdated"] = new(AuditActions.PolicyUpdated)
            {
                Before = payload => Copy(payload.GetProperty("before")),
                After = payload => Copy(payload.GetProperty("after")),
            },
            ["TeamRegistered"] = new(AuditActions.TeamRegistered) { After = payload => Pick(payload, TeamAttributes) },
            ["TeamAdminsChanged"] = new(AuditActions.TeamAdminsChanged)
            {
                Before = payload => Admins(payload.GetProperty("previousAdminSubjects")),
                After = payload => Admins(payload.GetProperty("adminSubjects")),
            },
            ["TeamScopeRegistered"] = new(AuditActions.TeamScopeRegistered)
            {
                After = payload => Pick(payload, ["scope"]),
            },
            ["ScopeApproved"] = new(AuditActions.ScopeApproved)
            {
                Before = _ => Status("Pending"),
                After = Approval,
                PayloadResource = Scope,
            },
            ["ScopeDisabled"] = Transition(AuditActions.ScopeDisabled, "Approved", "Disabled") with { PayloadResource = Scope },
            ["ScopeReopened"] = new(AuditActions.ScopeApproved)
            {
                Before = _ => Status("Disabled"),
                After = Approval,
                PayloadResource = Scope,
            },
            ["ScopeRejected"] = new(AuditActions.ScopeRejected)
            {
                Before = _ => Status("Pending"),
                HasReason = true,
                PayloadResource = Scope,
            },
            ["ScopeOwnerChanged"] = new(AuditActions.ScopeOwnerChanged)
            {
                Before = payload => Owner(payload.GetProperty("previousOwnerTeamId")),
                After = payload => Owner(payload.GetProperty("ownerTeamId")),
                PayloadResource = Scope,
            },
            ["ScopeSignatureRequirementChanged"] = new(AuditActions.ScopeSignatureRequirementChanged)
            {
                Before = payload => Requirement(!payload.GetProperty("required").GetBoolean()),
                After = payload => Requirement(payload.GetProperty("required").GetBoolean()),
                PayloadResource = Scope,
            },
            ["AccessRequested"] = new(AuditActions.AccessRequested) { After = payload => Pick(payload, GrantAttributes) },
            ["AccessApproved"] = new(AuditActions.AccessApproved)
            {
                Before = _ => Status("Requested"),
                After = payload => new JsonObject { ["status"] = "Active", ["scopes"] = Copy(payload.GetProperty("scopes")) },
            },
            ["AccessRejected"] = Transition(AuditActions.AccessRejected, "Requested", "Rejected") with { HasReason = true },
            ["AccessGrantAmendmentRequested"] = new(AuditActions.AccessGrantAmendmentRequested)
            {
                Before = payload => Pick(payload, ["scopes"]),
                After = payload => Pick(payload, ["pendingScopes"]),
            },
            ["AccessGrantAmended"] = new(AuditActions.AccessGrantAmended)
            {
                Before = payload => new JsonObject { ["scopes"] = Copy(payload.GetProperty("previousScopes")) },
                After = payload => Pick(payload, ["scopes"]),
            },
            ["AccessGrantAmendmentRejected"] = new(AuditActions.AccessGrantAmendmentRejected)
            {
                Before = payload => Pick(payload, ["rejectedScopes"]),
                HasReason = true,
            },
            ["AccessGrantRevoked"] = Transition(AuditActions.AccessGrantRevoked, "Active", "Revoked") with { HasReason = true },
            ["AnomalyDetected"] = new(AuditActions.AnomalyDetected)
            {
                After = payload => Copy(payload.GetProperty("details")),
                PayloadResource = ("ApiKey", "keyId"),
            },
            ["ImpossibleTravelDetected"] = new(AuditActions.ImpossibleTravelDetected)
            {
                After = Copy,
                PayloadResource = ("ApiKey", "keyId"),
            },
            ["TenantCreated"] = new(AuditActions.TenantCreated)
            {
                After = payload =>
                {
                    var after = Pick(payload, ["tenantId", "name"]);
                    after["status"] = "Active";
                    return after;
                },
            },
            ["TenantSuspended"] =
                Transition(AuditActions.TenantSuspended, "Active", "Suspended") with { HasReason = true },
            ["TenantReactivated"] = Transition(AuditActions.TenantReactivated, "Suspended", "Active"),
            ["ConsumerRegistered"] = new(AuditActions.ConsumerRegistered)
            {
                After = payload => Pick(payload, ConsumerAttributes),
            },
            ["ConsumerUpdated"] = new(AuditActions.ConsumerUpdated)
            {
                Before = payload => Copy(payload.GetProperty("before")),
                After = payload => Copy(payload.GetProperty("after")),
            },
            ["DetectionRuleCreated"] = new(AuditActions.DetectionRuleCreated)
            {
                After = payload => Copy(payload.GetProperty("rule")),
            },
            ["DetectionRuleUpdated"] = new(AuditActions.DetectionRuleUpdated)
            {
                Before = payload => Copy(payload.GetProperty("before")),
                After = payload => Copy(payload.GetProperty("after")),
            },
            ["DetectionRuleToggled"] = new(AuditActions.DetectionRuleToggled)
            {
                Before = payload => Activation(payload.GetProperty("previousIsActive")),
                After = payload => Activation(payload.GetProperty("isActive")),
            },
            ["AlertAcknowledged"] = Transition(AuditActions.AlertAcknowledged, "Open", "Acknowledged"),
            ["AlertResolved"] = new(AuditActions.AlertResolved)
            {
                Before = payload => Status(payload.GetProperty("previousStatus").GetString()),
                After = payload =>
                {
                    var after = Pick(payload, ["resolution"]);
                    after["status"] = "Resolved";
                    return after;
                },
            },
            ["AuditExportRequested"] = new(AuditActions.AuditExportRequested)
            {
                After = payload => Pick(payload, ["timeFrom", "timeTo", "format"]),
            },
            ["PlatformSettingsChanged"] = new(AuditActions.PlatformSettingsChanged)
            {
                Before = payload => Settings(payload, "before"),
                After = payload => Settings(payload, "after"),
            },
            ["SecurityAlertSettingsChanged"] = new(AuditActions.SecurityAlertSettingsChanged)
            {
                Before = payload => Pick(payload.GetProperty("before"), AlertSettingAttributes),
                After = payload => Pick(payload.GetProperty("after"), AlertSettingAttributes),
            },
            ["UserSignedOut"] = new(AuditActions.UserSignedOut)
            {
                After = payload => Pick(payload, ["revokedBefore"]),
                HasReason = true,
                PayloadResource = ("User", "subject"),
            },
            ["SecurityEventAlertAcknowledged"] = new(AuditActions.SecurityAlertAcknowledged)
            {
                Before = _ => Status("Open"),
                After = payload => HandledAlert(payload, "Acknowledged", ["type", "target"]),
            },
            ["SecurityEventAlertResolved"] = new(AuditActions.SecurityAlertResolved)
            {
                Before = payload => Status(payload.GetProperty("previousStatus").GetString()),
                After = payload => HandledAlert(payload, "Resolved", ["type", "target", "resolution"]),
            },
        };

    private static JsonObject HandledAlert(JsonElement payload, string status, IEnumerable<string> names)
    {
        var after = Pick(payload, names);
        after["status"] = status;
        return after;
    }

    private static JsonObject? Settings(JsonElement payload, string side)
        => payload.TryGetProperty(side, out var settings) ? Pick(settings, SettingAttributes) : null;

    private static JsonObject Suspension(JsonElement payload)
    {
        var after = Status("Suspended");
        if (payload.TryGetProperty("bySecurity", out var value) && value.ValueKind != JsonValueKind.Null)
            after["suspendedBySecurity"] = Copy(value);
        return after;
    }

    private static JsonObject Activation(JsonElement isActive) => new() { ["isActive"] = Copy(isActive) };

    private static AuditEventRule Transition(string action, string before, string after) =>
        new(action) { Before = _ => Status(before), After = _ => Status(after) };

    private static AuditEventRule FromPreviousStatus(string action, string after) => new(action)
    {
        Before = payload => Status(payload.GetProperty("previousStatus").GetString()),
        After = _ => Status(after),
    };

    // 升級前已寫入 outbox 的事件沒有 requiresSignature，不能因此整筆失敗。
    private static JsonObject Approval(JsonElement payload)
    {
        var after = Pick(payload, ["requiresSignature"]);
        after["status"] = "Approved";
        return after;
    }

    private static JsonNode? Copy(JsonElement element) => JsonNode.Parse(element.GetRawText());

    private static string? StringOr(JsonElement payload, string name, string fallback)
        => (payload.TryGetProperty(name, out var value) ? value.GetString() : null) ?? fallback;

    private static JsonObject Admins(JsonElement subjects) => new() { ["adminSubjects"] = Copy(subjects) };

    private static JsonObject Owner(JsonElement teamId) => new() { ["ownerTeamId"] = Copy(teamId) };

    private static JsonObject Requirement(bool required) => new() { ["requiresSignature"] = required };

    private static JsonObject Status(string? status) => new() { ["status"] = status };

    private static JsonObject Pick(JsonElement payload, IEnumerable<string> names)
    {
        var picked = new JsonObject();
        foreach (var name in names)
        {
            if (payload.TryGetProperty(name, out var value))
                picked[name] = Copy(value);
        }

        return picked;
    }
}
