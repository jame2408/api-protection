using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class ConsumerRepository(AppDbContext db) : IConsumerRepository
{
    public void Add(Consumer consumer)
        => db.Consumers.Add(consumer);

    public Task<Consumer?> GetAsync(string consumerId, string tenantId, CancellationToken cancel = default)
        => db.Consumers.FirstOrDefaultAsync(c => c.Id == consumerId && c.TenantId == tenantId, cancel);

    public Task<bool> ExistsByNameAsync(
        string name, string tenantId, string? excludeConsumerId = null, CancellationToken cancel = default)
        => db.Consumers.AnyAsync(
            c => c.TenantId == tenantId && c.Name == name && c.Id != excludeConsumerId, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
