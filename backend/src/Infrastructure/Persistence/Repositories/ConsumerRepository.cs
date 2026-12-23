using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class ConsumerRepository(AppDbContext db) : IConsumerRepository, IConsumerReadRepository
{
    public async Task<PageSlice<Consumer>> ListAsync(
        string tenantId, PageRequest<string> page, CancellationToken cancel = default)
    {
        var matching = db.Consumers.AsNoTracking().Where(c => c.TenantId == tenantId);
        var total = await matching.CountAsync(cancel);
        if (page.After is { } after)
        {
            var at = after.At.ToUniversalTime();
            var id = after.Id;
            matching = matching.Where(c => EF.Functions.LessThan(
                ValueTuple.Create(c.CreatedAt, c.Id), ValueTuple.Create(at, id)));
        }

        var items = await matching
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .Take(page.Take)
            .ToListAsync(cancel);

        return new PageSlice<Consumer>(items, total);
    }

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
