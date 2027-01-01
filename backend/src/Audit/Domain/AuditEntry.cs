namespace ApiKeyManagement.Audit.Domain;

/// <summary>Write-once record of one domain event (audit-compliance.md §1).</summary>
public sealed class AuditEntry
{
    /// <summary>The source event's id; also the deduplication key.</summary>
    public Guid EventId { get; init; }

    public string TenantId { get; init; } = string.Empty;
    public string ActorType { get; init; } = string.Empty;
    public string ActorId { get; init; } = string.Empty;
    public string ActorName { get; init; } = string.Empty;

    /// <summary>The OAuth client of the AI agent that acted for the actor; null without one.</summary>
    public string? ActorAgent { get; init; }

    public string Action { get; init; } = string.Empty;
    public string ResourceType { get; init; } = string.Empty;
    public string ResourceId { get; init; } = string.Empty;

    /// <summary>JSON; null for creations.</summary>
    public string? SnapshotBefore { get; init; }

    /// <summary>JSON.</summary>
    public string? SnapshotAfter { get; init; }

    public string? Reason { get; init; }
    public string? SourceIp { get; init; }
    public string? UserAgent { get; init; }
    public string? RequestId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public Guid CorrelationId { get; init; }
}
