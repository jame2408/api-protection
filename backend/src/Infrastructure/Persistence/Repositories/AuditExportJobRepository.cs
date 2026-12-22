using ApiKeyManagement.Audit.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AuditExportJobRepository(AppDbContext db) : IAuditExportJobRepository
{
    public void Add(AuditExportJob job) => db.AuditExportJobs.Add(job);

    public Task<AuditExportJob?> GetAsync(Guid id, string tenantId, CancellationToken cancel = default)
        => db.AuditExportJobs.SingleOrDefaultAsync(j => j.Id == id && j.TenantId == tenantId, cancel);

    public async Task<IReadOnlyList<Guid>> GetPendingIdsAsync(CancellationToken cancel = default)
        => await db.AuditExportJobs
            .Where(j => j.Status == AuditExportStatus.Processing)
            .OrderBy(j => j.CreatedAt)
            .Select(j => j.Id)
            .ToListAsync(cancel);

    public Task<AuditExportJob?> ReloadAsync(Guid id, CancellationToken cancel = default)
    {
        db.ChangeTracker.Clear();

        return db.AuditExportJobs.SingleOrDefaultAsync(j => j.Id == id, cancel);
    }

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
