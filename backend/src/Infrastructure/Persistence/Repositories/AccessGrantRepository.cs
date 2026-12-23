using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AccessGrantRepository(AppDbContext db) : IAccessGrantRepository
{
    public void Add(AccessGrant grant) => db.AccessGrants.Add(grant);

    public Task<bool> ExistsOpenAsync(
        Guid providerTeamId, Guid consumerTeamId, CancellationToken cancel = default)
        => db.AccessGrants.AnyAsync(
            g => g.ProviderTeamId == providerTeamId && g.ConsumerTeamId == consumerTeamId
                 && (g.Status == AccessGrantStatus.Requested || g.Status == AccessGrantStatus.Active),
            cancel);

    public Task<AccessGrant?> GetByIdAsync(Guid grantId, string tenantId, CancellationToken cancel = default)
        => db.AccessGrants.FirstOrDefaultAsync(g => g.Id == grantId && g.TenantId == tenantId, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
