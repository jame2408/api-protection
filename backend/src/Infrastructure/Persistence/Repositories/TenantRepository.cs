using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class TenantRepository(AppDbContext db) : ITenantRepository
{
    public void Add(Tenant tenant)
        => db.Tenants.Add(tenant);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
