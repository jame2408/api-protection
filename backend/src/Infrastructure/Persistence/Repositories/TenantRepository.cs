using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class TenantRepository(AppDbContext db) : ITenantRepository
{
    public void Add(Tenant tenant)
        => db.Tenants.Add(tenant);

    public Task<Tenant?> GetByIdAsync(string tenantId, CancellationToken cancel = default)
        => db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancel);

    public Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default)
        => db.Tenants.AnyAsync(t => t.Name == name, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
