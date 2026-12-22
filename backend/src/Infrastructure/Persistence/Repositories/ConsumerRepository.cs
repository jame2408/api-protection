using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class ConsumerRepository(AppDbContext db) : IConsumerRepository
{
    public void Add(Consumer consumer)
        => db.Consumers.Add(consumer);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
