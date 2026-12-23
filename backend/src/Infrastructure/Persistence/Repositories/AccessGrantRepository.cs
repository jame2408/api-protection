using ApiKeyManagement.SharedKernel.Application;
using ApiKeyManagement.TeamAccess.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AccessGrantRepository(AppDbContext db) : IAccessGrantRepository
{
    private const int MaxAttempts = 3;

    public void Add(AccessGrant grant) => db.AccessGrants.Add(grant);

    public Task<bool> ExistsOpenAsync(
        Guid providerTeamId, Guid consumerTeamId, CancellationToken cancel = default)
        => db.AccessGrants.AnyAsync(
            g => g.ProviderTeamId == providerTeamId && g.ConsumerTeamId == consumerTeamId
                 && (g.Status == AccessGrantStatus.Requested || g.Status == AccessGrantStatus.Active),
            cancel);

    public Task<bool> ExistsActiveWithScopeAsync(
        Guid providerTeamId, string scope, CancellationToken cancel = default)
        => db.AccessGrants.AnyAsync(
            g => g.ProviderTeamId == providerTeamId && g.Status == AccessGrantStatus.Active
                 && EF.Functions.JsonExists(g.Scopes, scope),
            cancel);

    public async Task<T> InScopeOwnershipAsync<T>(
        bool changing, Func<Task<T>> action, CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync(
            changing
                ? $"SELECT pg_advisory_xact_lock(hashtextextended('scope-ownership', 0))"
                : (FormattableString)$"SELECT pg_advisory_xact_lock_shared(hashtextextended('scope-ownership', 0))",
            cancel);

        var result = await action();
        await transaction.CommitAsync(cancel);

        return result;
    }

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
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await RunLockedAsync(grantId, action, cancel);
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsWriteCollision(ex))
            {
                // 丟掉讀到的舊版本與尚未落庫的事件，下一輪從資料庫重讀。
                db.ChangeTracker.Clear();
            }
        }
    }

    // 金鑰的其他寫入（鎖定、暫停、掃描…）不拿 grant lock，收回可能撞上它們。
    private static bool IsWriteCollision(Exception exception)
        => exception is DbUpdateConcurrencyException
            or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected } };

    private async Task<T> RunLockedAsync<T>(Guid grantId, Func<Task<T>> action, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await GrantLock.AcquireAsync(db, grantId, cancel);

        var result = await action();
        await transaction.CommitAsync(cancel);

        return result;
    }

    public Task SaveChangesAsync(CancellationToken cancel = default) => db.SaveChangesAsync(cancel);
}
