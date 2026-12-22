using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class ConsumerRepository(AppDbContext db) : IConsumerRepository
{
    public void Add(Consumer consumer)
        => db.Consumers.Add(consumer);

    public Task<bool> ExistsByNameAsync(string name, string tenantId, CancellationToken cancel = default)
        => db.Consumers.AnyAsync(c => c.TenantId == tenantId && c.Name == name, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
