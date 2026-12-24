namespace ApiKeyManagement.Audit.Domain;

/// <summary>An unfinished job waiting to be produced.</summary>
public sealed record PendingAuditExport(Guid Id, string TenantId);

public interface IAuditExportJobRepository
{
    /// <summary>
    /// Stores the job unless its tenant already holds <paramref name="maxProcessing"/> unfinished ones;
    /// concurrent calls cannot overshoot the limit.
    /// </summary>
    Task<bool> TryAddAsync(AuditExportJob job, int maxProcessing, CancellationToken cancel = default);

    Task<AuditExportJob?> GetAsync(Guid id, string tenantId, CancellationToken cancel = default);

    /// <summary>Oldest first.</summary>
    Task<IReadOnlyList<PendingAuditExport>> GetPendingAsync(CancellationToken cancel = default);

    /// <summary>
    /// The stored state of a job, discarding whatever a failed attempt left unsaved in the unit of work.
    /// </summary>
    Task<AuditExportJob?> ReloadAsync(Guid id, CancellationToken cancel = default);

    /// <summary>Stored at once, independent of <see cref="SaveChangesAsync"/>.</summary>
    Task AppendChunkAsync(AuditExportChunk chunk, CancellationToken cancel = default);

    Task DeleteFileAsync(Guid fileId, CancellationToken cancel = default);

    /// <summary>
    /// The file piece by piece, never held as a whole. No connection is held between two pieces: how fast
    /// they are taken is up to the client. Throws when a piece is missing, for instance purged meanwhile.
    /// </summary>
    IAsyncEnumerable<string> ReadFileAsync(Guid fileId, int chunkCount, CancellationToken cancel = default);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
