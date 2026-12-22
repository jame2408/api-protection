namespace ApiKeyManagement.Audit.Domain;

public sealed record AuditFilter(
    string TenantId,
    DateTimeOffset? TimeFrom = null,
    DateTimeOffset? TimeTo = null,
    string? ActorId = null,
    string? Action = null,
    string? ResourceType = null,
    string? ResourceId = null);

/// <summary>Keyset position: the last entry of the previous page.</summary>
public sealed record AuditCursor(DateTimeOffset OccurredAt, Guid EventId);

public sealed record AuditSearchCriteria(AuditFilter Filter, int Take, AuditCursor? After = null);

/// <param name="TotalCount">Everything matching the filters, not just this page.</param>
public sealed record AuditSearchResult(IReadOnlyList<AuditEntry> Entries, int TotalCount);
