using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.Domain.Exceptions;
using ApiKeyManagement.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class ApiKeyRepository(AppDbContext db) : IApiKeyRepository, IApiKeyReadRepository
{
    public Task<ApiKeyWithUsage?> GetWithUsageAsync(
        Guid keyId, string tenantId, CancellationToken cancel = default)
        => WithUsage(db.ApiKeys.AsNoTracking().Where(k => k.Id == keyId && k.TenantId == tenantId))
            .FirstOrDefaultAsync(cancel);

    public async Task<PageSlice<ApiKeyWithUsage>> ListAsync(
        KeyListFilter filter, PageRequest<Guid> page, CancellationToken cancel = default)
    {
        var matching = Matching(filter);
        var total = await matching.CountAsync(cancel);
        if (page.After is { } after)
        {
            var at = after.At.ToUniversalTime();
            var id = after.Id;
            matching = matching.Where(k => EF.Functions.LessThan(
                ValueTuple.Create(k.CreatedAt, k.Id), ValueTuple.Create(at, id)));
        }

        // join 不保證順序，排序放在最後。
        var items = await WithUsage(matching.OrderByDescending(k => k.CreatedAt).ThenByDescending(k => k.Id)
                .Take(page.Take))
            .ToListAsync(cancel);

        return new PageSlice<ApiKeyWithUsage>(
            items.OrderByDescending(r => r.Key.CreatedAt).ThenByDescending(r => r.Key.Id).ToList(), total);
    }

    public async Task<IReadOnlyList<TenantKeyCount>> CountUsableKeysOnOtherPeppersAsync(
        string pepperVersion, DateTimeOffset now, CancellationToken cancel = default)
    {
        var counts = await db.ApiKeys.AsNoTracking()
            .Where(k => k.CredentialType == CredentialType.Bearer
                && (k.PepperVersion == null || k.PepperVersion != pepperVersion)
                && k.Status != ApiKeyStatus.Revoked && k.Status != ApiKeyStatus.Expired
                && k.ExpiresAt > now)
            .GroupBy(k => k.TenantId)
            .Select(g => new { TenantId = g.Key, Keys = g.Count() })
            .OrderBy(c => c.TenantId)
            .ToListAsync(cancel);

        return counts.Select(c => new TenantKeyCount(c.TenantId, c.Keys)).ToList();
    }

    private IQueryable<ApiKey> Matching(KeyListFilter filter)
    {
        var query = db.ApiKeys.AsNoTracking().Where(k => k.TenantId == filter.TenantId);
        if (filter.ConsumerId is { } consumerId)
            query = query.Where(k => k.ConsumerId == consumerId);
        if (filter.Environment is { } environment)
            query = query.Where(k => k.Environment == environment);
        if (filter.Status is { } status)
            query = query.Where(k => k.Status == status);
        if (filter.CredentialType is { } credentialType)
            query = query.Where(k => k.CredentialType == credentialType);
        if (!string.IsNullOrEmpty(filter.Name))
        {
            var pattern = LikePattern.Contains(filter.Name);
            query = query.Where(k => EF.Functions.ILike(k.Name, pattern, LikePattern.EscapeCharacter));
        }

        if (filter.ExpiresBefore is { } expiresBefore)
        {
            // timestamptz 參數只收 UTC offset。
            var limit = expiresBefore.ToUniversalTime();
            query = query.Where(k => k.ExpiresAt < limit);
        }

        if (filter.UnusedSince is { } unusedSince)
        {
            var since = unusedSince.ToUniversalTime();
            query = query.Where(k =>
                db.ApiKeyUsage.Any(u => u.KeyId == k.Id && u.LastUsedAt < since)
                || (k.CreatedAt < since && !db.ApiKeyUsage.Any(u => u.KeyId == k.Id)));
        }

        return query;
    }

    private IQueryable<ApiKeyWithUsage> WithUsage(IQueryable<ApiKey> keys)
        => from key in keys
           join usage in db.ApiKeyUsage on key.Id equals usage.KeyId into usages
           from usage in usages.DefaultIfEmpty()
           select new ApiKeyWithUsage(key, (DateTimeOffset?)usage.LastUsedAt);

    public async Task SaveAsync(ApiKey apiKey, CancellationToken cancel = default)
    {
        db.ApiKeys.Add(apiKey);
        await db.SaveChangesAsync(cancel);
    }

    public async Task<T> InConsumerScopeAsync<T>(
        string tenantId, string consumerId, string environment, Func<Task<T>> action,
        CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // 交易級 advisory lock：隨 commit / rollback 釋放。
        var scope = $"api-key-create:{tenantId}/{consumerId}/{environment}";
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({scope}, 0))", cancel);

        var result = await action();
        await transaction.CommitAsync(cancel);

        return result;
    }

    public Task LockGrantAsync(Guid grantId, CancellationToken cancel = default)
        => GrantLock.AcquireAsync(db, grantId, cancel);

    public async Task<IReadOnlyList<ApiKey>> GetNonTerminalByGrantAsync(
        Guid grantId, string tenantId, CancellationToken cancel = default)
        => await db.ApiKeys.Where(k =>
            k.GrantId == grantId &&
            k.TenantId == tenantId &&
            k.Status != ApiKeyStatus.Revoked &&
            k.Status != ApiKeyStatus.Expired).ToListAsync(cancel);

    public async Task<IReadOnlyList<string>> ListTenantsOfOtherHoldersAsync(
        string scope, string tenantId, string consumerId, CancellationToken cancel = default)
        => await db.ApiKeys.AsNoTracking()
            .Where(k =>
                EF.Functions.JsonExists(k.Scopes, scope) &&
                (k.TenantId != tenantId || k.ConsumerId != consumerId) &&
                k.Status != ApiKeyStatus.Revoked &&
                k.Status != ApiKeyStatus.Expired)
            .Select(k => k.TenantId)
            .ToListAsync(cancel);

    public Task<bool> ExistsThumbprintAsync(
        string tenantId, string publicKeyThumbprint, CancellationToken cancel = default)
        => db.ApiKeys.AnyAsync(
            k => k.TenantId == tenantId && k.PublicKeyThumbprint == publicKeyThumbprint, cancel);

    public async Task<IReadOnlyList<string>> ListTenantsOfHoldersAsync(
        string scope, CancellationToken cancel = default)
        => await db.ApiKeys.AsNoTracking()
            .Where(k =>
                EF.Functions.JsonExists(k.Scopes, scope) &&
                k.Status != ApiKeyStatus.Revoked &&
                k.Status != ApiKeyStatus.Expired)
            .Select(k => k.TenantId)
            .ToListAsync(cancel);

    public async Task<IReadOnlyList<string>> ListTenantsOfBearerHoldersAsync(
        string scope, CancellationToken cancel = default)
        => await db.ApiKeys.AsNoTracking()
            .Where(k =>
                EF.Functions.JsonExists(k.Scopes, scope) &&
                k.CredentialType == CredentialType.Bearer &&
                k.Status != ApiKeyStatus.Revoked &&
                k.Status != ApiKeyStatus.Expired)
            .Select(k => k.TenantId)
            .ToListAsync(cancel);

    public async Task<int> CountActiveAsync(
        string consumerId, string environment, string tenantId, CancellationToken cancel = default)
    {
        return await db.ApiKeys.CountAsync(k =>
            k.ConsumerId == consumerId &&
            k.Environment == environment &&
            k.TenantId == tenantId &&
            k.Status == ApiKeyStatus.Active, cancel);
    }

    public async Task<bool> ExistsNameAsync(
        string name, string consumerId, string environment, string tenantId,
        CancellationToken cancel = default)
    {
        return await db.ApiKeys.AnyAsync(k =>
            k.Name == name &&
            k.ConsumerId == consumerId &&
            k.Environment == environment &&
            k.TenantId == tenantId, cancel);
    }

    public async Task<bool> ExistsRotatingAsync(
        string consumerId, string environment, string tenantId, CancellationToken cancel = default)
    {
        return await db.ApiKeys.AnyAsync(k =>
            k.ConsumerId == consumerId &&
            k.Environment == environment &&
            k.TenantId == tenantId &&
            (k.Status == ApiKeyStatus.Rotating
                || (k.Status == ApiKeyStatus.Suspended && k.SuccessorKeyId != null)), cancel);
    }

    // Tracked (no AsNoTracking) — caller mutates and persists via UpdateAsync.
    public async Task<ApiKey?> GetByIdAsync(Guid keyId, string tenantId, CancellationToken cancel = default)
    {
        return await db.ApiKeys.FirstOrDefaultAsync(k =>
            k.Id == keyId &&
            k.TenantId == tenantId, cancel);
    }

    public async Task UpdateAsync(ApiKey apiKey, CancellationToken cancel = default)
    {
        try
        {
            await db.SaveChangesAsync(cancel);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            db.ChangeTracker.Clear();
            throw new KeyWriteConflictException(apiKey.Id, ex);
        }
        catch
        {
            // 偵測引擎會在同一 scope 重試鎖定：不清掉追蹤狀態，重讀會拿到沒落庫的 Locked。
            db.ChangeTracker.Clear();
            throw;
        }
    }

    // Tracked (no AsNoTracking) — caller (RevokeLeakedKeysHandler) mutates and persists each
    // match via UpdateAsync, same reasoning as GetByIdAsync above.
    public async Task<IReadOnlyList<ApiKey>> GetNonTerminalByPrefixAsync(
        string keyPrefix, CancellationToken cancel = default)
    {
        return await db.ApiKeys.Where(k =>
            k.KeyPrefix == keyPrefix &&
            k.Status != ApiKeyStatus.Revoked &&
            k.Status != ApiKeyStatus.Expired).ToListAsync(cancel);
    }

    public async Task<IReadOnlyList<string>> GetTenantIdsByPrefixAsync(
        string keyPrefix, CancellationToken cancel = default)
    {
        return await db.ApiKeys
            .Where(k => k.KeyPrefix == keyPrefix)
            .Select(k => k.TenantId)
            .Distinct()
            .ToListAsync(cancel);
    }

    // Tracked (no AsNoTracking) — caller (CompleteGracePeriodScanHandler) mutates and persists
    // each match, same reasoning as GetNonTerminalByPrefixAsync above. Cross-tenant: no tenantId
    // filter (System Agent scan scope, IApiKeyRepository.cs).
    public async Task<IReadOnlyList<ApiKey>> GetGraceExpiredAsync(
        DateTimeOffset now, CancellationToken cancel = default)
    {
        return await db.ApiKeys
            .Where(k => k.GraceDeadline <= now
                && (k.Status == ApiKeyStatus.Rotating
                    || (k.Status == ApiKeyStatus.Suspended && k.SuccessorKeyId != null)))
            .ToListAsync(cancel);
    }

    // Tracked (no AsNoTracking) — caller (ExpireKeyScanHandler) mutates and persists each match,
    // same reasoning as GetGraceExpiredAsync above. Cross-tenant: no tenantId filter (System Agent
    // scan scope, IApiKeyRepository.cs). The terminal-state filter keeps a terminal key from being
    // expired again, but currently has no scenario coverage of its own: scenario 6 ("已在終態") seeds
    // with the default +30-day expiresAt, so the date predicate already excludes it before the
    // terminal-state filter would ever matter — kept per the guard's design intent, not because a
    // scenario currently forces it.
    public async Task<IReadOnlyList<ApiKey>> GetExpiredNonTerminalAsync(
        DateTimeOffset now, CancellationToken cancel = default)
    {
        return await db.ApiKeys.Where(k =>
            k.ExpiresAt <= now &&
            k.Status != ApiKeyStatus.Revoked &&
            k.Status != ApiKeyStatus.Expired).ToListAsync(cancel);
    }

    // ADR-017 Rule 6(a): the unique index on KeyHash makes this an equality lookup, not a scan.
    public async Task<ApiKey?> GetByKeyHashAsync(string keyHash, CancellationToken cancel = default)
    {
        return await db.ApiKeys.AsNoTracking()
            .FirstOrDefaultAsync(k => k.KeyHash == keyHash, cancel);
    }
}
