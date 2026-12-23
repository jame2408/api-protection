using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class TenantRepository(AppDbContext db) : ITenantRepository, ITenantReadRepository
{
    public async Task<PageSlice<Tenant>> ListAsync(
        TenantListFilter filter, PageRequest<string> page, CancellationToken cancel = default)
    {
        var matching = db.Tenants.AsNoTracking();
        if (filter.Status is { } status)
            matching = matching.Where(t => t.Status == status);
        if (!string.IsNullOrEmpty(filter.Name))
        {
            var pattern = LikePattern.Contains(filter.Name);
            matching = matching.Where(t => EF.Functions.ILike(t.Name, pattern, LikePattern.EscapeCharacter));
        }

        var total = await matching.CountAsync(cancel);
        if (page.After is { } after)
        {
            var at = after.At.ToUniversalTime();
            var id = after.Id;
            matching = matching.Where(t => EF.Functions.LessThan(
                ValueTuple.Create(t.CreatedAt, t.Id), ValueTuple.Create(at, id)));
        }

        var items = await matching
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Take(page.Take)
            .ToListAsync(cancel);

        return new PageSlice<Tenant>(items, total);
    }

    public void Add(Tenant tenant)
        => db.Tenants.Add(tenant);

    public Task<Tenant?> GetByIdAsync(string tenantId, CancellationToken cancel = default)
        => db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancel);

    public Task<bool> ExistsByNameAsync(string name, CancellationToken cancel = default)
        => db.Tenants.AnyAsync(t => t.Name == name, cancel);

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);
}
