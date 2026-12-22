namespace ApiKeyManagement.Audit.Domain;

public interface IAuditExportJobRepository
{
    void Add(AuditExportJob job);

    Task<AuditExportJob?> GetAsync(Guid id, string tenantId, CancellationToken cancel = default);

    /// <summary>Oldest first.</summary>
    Task<IReadOnlyList<AuditExportJob>> GetPendingAsync(CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
