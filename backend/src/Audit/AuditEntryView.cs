using System.Text.Json;
using ApiKeyManagement.Audit.Domain;

namespace ApiKeyManagement.Audit;

/// <summary>Wire shape of one entry (api-spec.md §3.5.1), shared by search and export.</summary>
public sealed record AuditEntryView(
    Guid EventId,
    string TenantId,
    AuditActorView Actor,
    string Action,
    string ResourceType,
    string ResourceId,
    JsonElement? SnapshotBefore,
    JsonElement? SnapshotAfter,
    string? Reason,
    AuditContextView Context,
    Guid CorrelationId,
    DateTimeOffset OccurredAt)
{
    public static AuditEntryView From(AuditEntry entry) => new(
        entry.EventId,
        entry.TenantId,
        new AuditActorView(entry.ActorType, entry.ActorId, entry.ActorName),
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

public sealed record AuditActorView(string Type, string Id, string Name);

public sealed record AuditContextView(string? SourceIp, string? UserAgent, string? RequestId);
