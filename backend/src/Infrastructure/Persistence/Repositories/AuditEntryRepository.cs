using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class AuditEntryRepository(AppDbContext db) : IAuditEntryRepository, IAuditRetentionImpact
{
    public Task<int> CountOlderThanAsync(DateTimeOffset cutoff, int limit, CancellationToken cancel = default)
    {
        var before = cutoff.ToUniversalTime();

        return db.AuditEntries.Where(e => e.OccurredAt < before).Take(limit).CountAsync(cancel);
    }

    public Task<bool> ExistsAsync(Guid eventId, CancellationToken cancel = default)
        => db.AuditEntries.AnyAsync(e => e.EventId == eventId, cancel);

    public async Task<AuditSearchResult> SearchAsync(
        AuditSearchCriteria criteria, CancellationToken cancel = default)
    {
        var matching = Matching(criteria.Filter);
        var total = await matching.CountAsync(cancel);
        var page = matching;
        if (criteria.After is { } after)
        {
            // row value 比較：(OccurredAt, EventId) < (游標)，與排序鍵一致且可走索引。
            var occurredAt = after.OccurredAt.ToUniversalTime();
            var eventId = after.EventId;
            page = page.Where(e => EF.Functions.LessThan(
                ValueTuple.Create(e.OccurredAt, e.EventId), ValueTuple.Create(occurredAt, eventId)));
        }

        var entries = await page
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.EventId)
            .Take(criteria.Take)
            .ToListAsync(cancel);

        return new AuditSearchResult(entries, total);
    }

    public Task<int> CountUpToAsync(AuditFilter filter, int limit, CancellationToken cancel = default)
        => Matching(filter).Take(limit).CountAsync(cancel);

    public async Task<IReadOnlyList<AuditEntry>> ListAsync(
        AuditFilter filter, AuditCursor? after, int take, CancellationToken cancel = default)
    {
        var page = Matching(filter);
        if (after is not null)
        {
            var occurredAt = after.OccurredAt.ToUniversalTime();
            var eventId = after.EventId;
            page = page.Where(e => EF.Functions.GreaterThan(
                ValueTuple.Create(e.OccurredAt, e.EventId), ValueTuple.Create(occurredAt, eventId)));
        }

        return await page
            .OrderBy(e => e.OccurredAt)
            .ThenBy(e => e.EventId)
            .Take(take)
            .ToListAsync(cancel);
    }

    private IQueryable<AuditEntry> Matching(AuditFilter filter)
    {
        var query = db.AuditEntries.AsNoTracking().Where(e => e.TenantId == filter.TenantId);
        // timestamptz 參數只接受 UTC。
        if (filter.TimeFrom?.ToUniversalTime() is { } from)
            query = query.Where(e => e.OccurredAt >= from);
        if (filter.TimeTo?.ToUniversalTime() is { } to)
            query = query.Where(e => e.OccurredAt <= to);
        if (filter.ActorId is { } actorId)
            query = query.Where(e => e.ActorId == actorId);
        if (filter.Action is { } action)
            query = query.Where(e => e.Action == action);
        if (filter.ResourceType is { } resourceType)
            query = query.Where(e => e.ResourceType == resourceType);
        if (filter.ResourceId is { } resourceId)
            query = query.Where(e => e.ResourceId == resourceId);

        return query;
    }

    public async Task<bool> AppendAsync(AuditEntry entry, CancellationToken cancel = default)
    {
        db.AuditEntries.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancel);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // 並行重投：另一個消費者先寫入了。這不是錯誤，不該進重試。
            db.Entry(entry).State = EntityState.Detached;
            return false;
        }

        return true;
    }
}
