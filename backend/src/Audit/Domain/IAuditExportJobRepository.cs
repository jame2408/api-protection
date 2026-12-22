namespace ApiKeyManagement.Audit.Domain;

public interface IAuditExportJobRepository
{
    void Add(AuditExportJob job);

    Task<AuditExportJob?> GetAsync(Guid id, string tenantId, CancellationToken cancel = default);

    /// <summary>Oldest first.</summary>
    Task<IReadOnlyList<Guid>> GetPendingIdsAsync(CancellationToken cancel = default);

    /// <summary>
    /// The stored state of a job, discarding whatever a failed attempt left unsaved in the unit of work.
    /// </summary>
    Task<AuditExportJob?> ReloadAsync(Guid id, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
