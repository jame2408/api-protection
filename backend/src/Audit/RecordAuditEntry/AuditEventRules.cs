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
    /// Monitoring events come from an alert aggregate, but the audited resource is the key named
    /// in the payload.
    /// </summary>
    public bool ResourceIsPayloadKey { get; init; }
}

/// <summary>The single event type → extraction mapping (audit-compliance.md §3.2).</summary>
internal static class AuditEventRules
{
    // 白名單而非整包複製：事件日後多了欄位（例如 hash）也不會流進稽核紀錄。
    private static readonly string[] KeyAttributes =
    [
        "keyId", "consumerId", "tenantId", "name", "environment", "scopes", "keyPrefix", "expiresAt", "policyId"
    ];

    public static readonly IReadOnlyDictionary<string, AuditEventRule> ByEventType =
        new Dictionary<string, AuditEventRule>(StringComparer.Ordinal)
        {
            ["KeyCreated"] = new(AuditActions.KeyCreated) { After = payload => Pick(payload, KeyAttributes) },
            ["KeyRevoked"] = new(AuditActions.KeyRevoked)
            {
                Before = payload => Status(payload.GetProperty("previousStatus").GetString()),
                After = _ => Status("Revoked"),
                HasReason = true,
            },
            ["PolicyUpdated"] = new(AuditActions.PolicyUpdated)
            {
                Before = payload => Copy(payload.GetProperty("before")),
                After = payload => Copy(payload.GetProperty("after")),
            },
            ["AnomalyDetected"] = new(AuditActions.AnomalyDetected)
            {
                After = payload => Copy(payload.GetProperty("details")),
                ResourceIsPayloadKey = true,
            },
        };

    private static JsonNode? Copy(JsonElement element) => JsonNode.Parse(element.GetRawText());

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
