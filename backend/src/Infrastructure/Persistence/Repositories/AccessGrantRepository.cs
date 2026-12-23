using ApiKeyManagement.SharedKernel.Application;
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

    public async Task<PageSlice<AccessGrant>> ListAsync(
        AccessGrantFilter filter, PageRequest<Guid> page, CancellationToken cancel = default)
    {
        var matching = db.AccessGrants.AsNoTracking().Where(g => g.TenantId == filter.TenantId);
        if (filter.ProviderTeamId is { } providerTeamId)
            matching = matching.Where(g => g.ProviderTeamId == providerTeamId);
        if (filter.ConsumerTeamId is { } consumerTeamId)
            matching = matching.Where(g => g.ConsumerTeamId == consumerTeamId);
        if (filter.Status is { } status)
            matching = matching.Where(g => g.Status == status);
        if (filter.VisibleToTeamIds is { } teamIds)
            matching = matching.Where(g => teamIds.Contains(g.ProviderTeamId) || teamIds.Contains(g.ConsumerTeamId));

        var total = await matching.CountAsync(cancel);
        if (page.After is { } after)
        {
            var at = after.At.ToUniversalTime();
            var id = after.Id;
            matching = matching.Where(g => EF.Functions.LessThan(
                ValueTuple.Create(g.CreatedAt, g.Id), ValueTuple.Create(at, id)));
        }

        var items = await matching.OrderByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id)
            .Take(page.Take)
            .ToListAsync(cancel);

        return new PageSlice<AccessGrant>(items, total);
    }

    public Task<AccessGrant?> FindAsync(Guid grantId, string tenantId, CancellationToken cancel = default)
        => db.AccessGrants.AsNoTracking()
            .FirstOrDefaultAsync(g => g.Id == grantId && g.TenantId == tenantId, cancel);

    public async Task<T> InGrantScopeAsync<T>(
        Guid grantId, Func<Task<T>> action, CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await GrantLock.AcquireAsync(db, grantId, cancel);

        var result = await action();
        await transaction.CommitAsync(cancel);

        return result;
    }

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
