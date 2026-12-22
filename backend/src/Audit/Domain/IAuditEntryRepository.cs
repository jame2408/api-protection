namespace ApiKeyManagement.Audit.Domain;

/// <summary>Append-only: no update or delete (audit-compliance.md §5).</summary>
public interface IAuditEntryRepository
{
    Task AppendAsync(AuditEntry entry, CancellationToken cancel = default);
}
