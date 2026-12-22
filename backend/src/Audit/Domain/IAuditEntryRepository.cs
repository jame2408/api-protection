namespace ApiKeyManagement.Audit.Domain;

/// <summary>Append-only: no update or delete (audit-compliance.md §5).</summary>
public interface IAuditEntryRepository
{
    Task<bool> ExistsAsync(Guid eventId, CancellationToken cancel = default);

    /// <returns>False when an entry for the same event already exists.</returns>
    Task<bool> AppendAsync(AuditEntry entry, CancellationToken cancel = default);
}
