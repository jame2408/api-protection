using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class UsageBaselineRepository(AppDbContext db) : IUsageBaselineRepository
{
    private const string Consumer = "monitoring";

    public async Task<IReadOnlyList<UsageBaseline>> ListAsync(
        IReadOnlyCollection<Guid> keyIds, CancellationToken cancel = default)
        => await db.UsageBaselines.AsNoTracking().Where(b => keyIds.Contains(b.Id)).ToListAsync(cancel);

    public void Add(UsageBaseline baseline)
        => db.UsageBaselines.Add(baseline);

    public async Task<T> InKeyScopeAsync<T>(
        Guid keyId, Func<Task<T>> action, CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // 列可能還不存在，列鎖鎖不到；交易級 advisory lock 隨 commit / rollback 釋放。
        var scope = $"usage-baseline:{keyId}";
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({scope}, 0))", cancel);

        var result = await action();
        await transaction.CommitAsync(cancel);
        // 每小時的計算在同一個 scope 走過所有金鑰，留著追蹤會讓記憶體隨金鑰數成長。
        db.ChangeTracker.Clear();

        return result;
    }

    public async Task<IReadOnlyList<Guid>> ListCalculableAsync(
        DateTimeOffset startedBy, Guid after, int take, CancellationToken cancel = default)
    {
        var until = startedBy.ToUniversalTime();
        return await db.UsageBaselines
            .Where(b => (b.Status == BaselineStatus.Observing || b.Status == BaselineStatus.Active)
                && b.ObservationStartedAt <= until
                && b.Id > after)
            .OrderBy(b => b.Id)
            .Select(b => b.Id)
            .Take(take)
            .ToListAsync(cancel);
    }

    public IAsyncEnumerable<UsageMinuteBucket> ReadMinuteBucketsAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until)
    {
        var (first, end) = (since.ToUniversalTime(), until.ToUniversalTime());
        return db.UsageMinuteBuckets.AsNoTracking()
            .Where(b => b.KeyId == keyId && b.MinuteStart >= first && b.MinuteStart < end)
            .AsAsyncEnumerable();
    }

    public Task DeleteMinuteBucketsBeforeAsync(DateTimeOffset before, CancellationToken cancel = default)
    {
        var first = before.ToUniversalTime();
        return db.UsageMinuteBuckets.Where(b => b.MinuteStart < first).ExecuteDeleteAsync(cancel);
    }

    public Task<bool> IsEventProcessedAsync(Guid eventId, CancellationToken cancel = default)
        => db.ProcessedEvents.AnyAsync(e => e.Consumer == Consumer && e.EventId == eventId, cancel);

    public void MarkEventProcessed(Guid eventId, DateTimeOffset at)
        => db.ProcessedEvents.Add(new ProcessedEvent(Consumer, eventId, at.ToUniversalTime()));

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);

    public Task<UsageBaseline?> GetAsync(Guid keyId, CancellationToken cancel = default)
        => db.UsageBaselines.FirstOrDefaultAsync(b => b.Id == keyId, cancel);
}
