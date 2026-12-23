using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AuditExportJobRepository(AppDbContext db) : IAuditExportJobRepository
{
    public async Task<bool> TryAddAsync(
        AuditExportJob job, int maxProcessing, CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // 交易級 advisory lock：同租戶的併發請求依序計數。
        var scope = $"audit-export:{job.TenantId}";
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({scope}, 0))", cancel);

        var processing = await db.AuditExportJobs.CountAsync(
            j => j.TenantId == job.TenantId && j.Status == AuditExportStatus.Processing, cancel);
        if (processing >= maxProcessing)
            return false;

        db.AuditExportJobs.Add(job);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);

        return true;
    }

    public Task<AuditExportJob?> GetAsync(Guid id, string tenantId, CancellationToken cancel = default)
        => db.AuditExportJobs.SingleOrDefaultAsync(j => j.Id == id && j.TenantId == tenantId, cancel);

    public async Task<IReadOnlyList<PendingAuditExport>> GetPendingAsync(CancellationToken cancel = default)
        => await db.AuditExportJobs
            .Where(j => j.Status == AuditExportStatus.Processing)
            .OrderBy(j => j.CreatedAt)
            .Select(j => new PendingAuditExport(j.Id, j.TenantId))
            .ToListAsync(cancel);

    public Task<AuditExportJob?> ReloadAsync(Guid id, CancellationToken cancel = default)
    {
        db.ChangeTracker.Clear();

        return db.AuditExportJobs.SingleOrDefaultAsync(j => j.Id == id, cancel);
    }

    public Task AppendChunkAsync(Guid id, int sequence, string content, CancellationToken cancel = default)
        // 不進變更追蹤：否則整份檔案仍會留在記憶體。
        => db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "AuditExportChunks" ("JobId", "Sequence", "Content") VALUES ({id}, {sequence}, {content})
            """,
            cancel);

    public Task DeleteChunksAsync(Guid id, CancellationToken cancel = default)
        => db.AuditExportChunks.Where(c => c.JobId == id).ExecuteDeleteAsync(cancel);

    public IAsyncEnumerable<string> ReadChunksAsync(Guid id)
        => db.AuditExportChunks.AsNoTracking()
            .Where(c => c.JobId == id)
            .OrderBy(c => c.Sequence)
            .Select(c => c.Content)
            .AsAsyncEnumerable();

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
