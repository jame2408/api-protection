using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit;

/// <summary>Wire shape of one entry (api-spec.md §3.5.1), shared by search and export.</summary>
public sealed record AuditEntryView(
    Guid EventId,
    string TenantId,
    AuditActorView Actor,
    [property: AuditActionValues]
    string Action,
    [property: Description("例如 ApiKey、AccessPolicy、SecurityAlert、Team、AccessGrant")]
    string ResourceType,
    string ResourceId,
    [property: Description("變更前的內容，欄位依 action 而定")]
    JsonElement? SnapshotBefore,
    [property: Description("變更後的內容，欄位依 action 而定")]
    JsonElement? SnapshotAfter,
    string? Reason,
    AuditContextView Context,
    Guid CorrelationId,
    DateTimeOffset OccurredAt)
{
    public static AuditEntryView From(AuditEntry entry) => new(
        entry.EventId,
        entry.TenantId,
        new AuditActorView(entry.ActorType, entry.ActorId, entry.ActorName, entry.ActorAgent),
        entry.Action,
        entry.ResourceType,
        entry.ResourceId,
        Json(entry.SnapshotBefore),
        Json(entry.SnapshotAfter),
        entry.Reason,
        new AuditContextView(entry.SourceIp, entry.UserAgent, entry.RequestId),
        entry.CorrelationId,
        entry.OccurredAt);

    private static JsonElement? Json(string? snapshot) =>
        snapshot is null ? null : JsonSerializer.Deserialize<JsonElement>(snapshot);
}

public sealed record AuditActorView(
    [property: AllowedValues("User", "System")] string Type,
    string Id,
    string Name,
    [property: Description("代替此人操作的 AI 代理人的 OAuth client；本人操作時沒有此欄位")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Agent = null);

public sealed record AuditContextView(string? SourceIp, string? UserAgent, string? RequestId);
