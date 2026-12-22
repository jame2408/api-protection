namespace ApiKeyManagement.Audit.Domain;

public sealed record AuditSearchCriteria(string TenantId, int Take);

/// <param name="TotalCount">Everything matching the filters, not just this page.</param>
public sealed record AuditSearchResult(IReadOnlyList<AuditEntry> Entries, int TotalCount);
