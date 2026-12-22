using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class UsageBaselineRepository(AppDbContext db) : IUsageBaselineRepository
{
    public Task<UsageBaseline?> GetAsync(Guid keyId, CancellationToken cancel = default)
        => db.UsageBaselines.FirstOrDefaultAsync(b => b.Id == keyId, cancel);
}
