using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class TeamRepository(AppDbContext db) : ITeamRepository
{
    public void Add(Team team) => db.Teams.Add(team);

    public Task<Team?> GetByConsumerAsync(string tenantId, string consumerId, CancellationToken cancel = default)
        => db.Teams.FirstOrDefaultAsync(t => t.TenantId == tenantId && t.ConsumerId == consumerId, cancel);

    public async Task<IReadOnlyList<Team>> ListByIdsAsync(
        IReadOnlyList<Guid> teamIds, CancellationToken cancel = default)
        => await db.Teams.AsNoTracking().Where(t => teamIds.Contains(t.Id)).ToListAsync(cancel);

    public Task<bool> ExistsNameAsync(string tenantId, string name, CancellationToken cancel = default)
        => db.Teams.AnyAsync(t => t.TenantId == tenantId && t.Name == name, cancel);

    public Task<Team?> GetByIdAsync(Guid teamId, string tenantId, CancellationToken cancel = default)
        => db.Teams.FirstOrDefaultAsync(t => t.Id == teamId && t.TenantId == tenantId, cancel);

    public Task<Team?> FindAsync(Guid teamId, CancellationToken cancel = default)
        => db.Teams.FirstOrDefaultAsync(t => t.Id == teamId, cancel);

    public async Task<PageSlice<Team>> ListAsync(
        string tenantId, PageRequest<Guid> page, CancellationToken cancel = default)
    {
        var matching = db.Teams.AsNoTracking().Where(t => t.TenantId == tenantId);
        var total = await matching.CountAsync(cancel);
        if (page.After is { } after)
        {
            var at = after.At.ToUniversalTime();
            var id = after.Id;
            matching = matching.Where(t => EF.Functions.LessThan(
                ValueTuple.Create(t.CreatedAt, t.Id), ValueTuple.Create(at, id)));
        }

        var items = await matching.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
            .Take(page.Take)
            .ToListAsync(cancel);

        return new PageSlice<Team>(items, total);
    }

    public async Task<IReadOnlyList<Team>> ListAllAsync(string tenantId, CancellationToken cancel = default)
        => await db.Teams.AsNoTracking().Where(t => t.TenantId == tenantId).ToListAsync(cancel);

    public async Task<T> InScopeRegistrationAsync<T>(
        string tenantId, Func<Task<T>> action, CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var scope = $"scope-registration:{tenantId}";
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({scope}, 0))", cancel);

        var result = await action();
        await transaction.CommitAsync(cancel);

        return result;
    }

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
