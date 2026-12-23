using ApiKeyManagement.TeamAccess.Domain;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AccessGrantRepository(AppDbContext db) : IAccessGrantRepository
{
    public void Add(AccessGrant grant) => db.AccessGrants.Add(grant);

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
