namespace ApiKeyManagement.Audit.Domain;

/// <summary>Append-only: no update or delete (audit-compliance.md §5).</summary>
public interface IAuditEntryRepository
{
    Task<bool> ExistsAsync(Guid eventId, CancellationToken cancel = default);

    /// <summary>Newest first; ties broken by EventId, descending.</summary>
    Task<AuditSearchResult> SearchAsync(AuditSearchCriteria criteria, CancellationToken cancel = default);

    /// <summary>The first <paramref name="take"/> matches, oldest first.</summary>
    Task<IReadOnlyList<AuditEntry>> ListAsync(AuditFilter filter, int take, CancellationToken cancel = default);

    /// <returns>False when an entry for the same event already exists.</returns>
    Task<bool> AppendAsync(AuditEntry entry, CancellationToken cancel = default);
}
