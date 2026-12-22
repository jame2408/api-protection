namespace ApiKeyManagement.Audit.Domain;

public sealed record AuditFilter(
    string TenantId,
    DateTimeOffset? TimeFrom = null,
    DateTimeOffset? TimeTo = null,
    string? ActorId = null,
    string? Action = null,
    string? ResourceType = null,
    string? ResourceId = null);

public sealed record AuditSearchCriteria(AuditFilter Filter, int Take);

/// <param name="TotalCount">Everything matching the filters, not just this page.</param>
public sealed record AuditSearchResult(IReadOnlyList<AuditEntry> Entries, int TotalCount);
