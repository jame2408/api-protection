using ApiKeyManagement.Monitoring.Domain;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Persistence.Repositories;

public class UsageBaselineRepository(AppDbContext db) : IUsageBaselineRepository
{
    private const string Consumer = "monitoring";

    public void Add(UsageBaseline baseline)
        => db.UsageBaselines.Add(baseline);

    public Task<bool> IsEventProcessedAsync(Guid eventId, CancellationToken cancel = default)
        => db.ProcessedEvents.AnyAsync(e => e.Consumer == Consumer && e.EventId == eventId, cancel);

    public void MarkEventProcessed(Guid eventId, DateTimeOffset at)
        => db.ProcessedEvents.Add(new ProcessedEvent(Consumer, eventId, at.ToUniversalTime()));

    public Task SaveChangesAsync(CancellationToken cancel = default)
        => db.SaveChangesAsync(cancel);

    public Task<UsageBaseline?> GetAsync(Guid keyId, CancellationToken cancel = default)
        => db.UsageBaselines.FirstOrDefaultAsync(b => b.Id == keyId, cancel);
}
