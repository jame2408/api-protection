using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class UsageBaselineRepository(AppDbContext db) : IUsageBaselineRepository
{
    private const string Consumer = "monitoring";

    public void Add(UsageBaseline baseline)
        => db.UsageBaselines.Add(baseline);

    public async Task<IReadOnlyList<UsageBaseline>> GetCalculableAsync(
        DateTimeOffset startedBy, CancellationToken cancel = default)
    {
        var until = startedBy.ToUniversalTime();
        return await db.UsageBaselines
            .Where(b => (b.Status == BaselineStatus.Observing || b.Status == BaselineStatus.Active)
                && b.ObservationStartedAt <= until)
            .ToListAsync(cancel);
    }

    public async Task<IReadOnlyList<UsageMinuteBucket>> GetMinuteBucketsAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default)
    {
        var (first, end) = (since.ToUniversalTime(), until.ToUniversalTime());
        return await db.UsageMinuteBuckets.AsNoTracking()
            .Where(b => b.KeyId == keyId && b.MinuteStart >= first && b.MinuteStart < end)
            .ToListAsync(cancel);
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
