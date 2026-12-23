using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Configuration section "Retention".</summary>
public sealed class RetentionOptions
{
    public const string SectionName = "Retention";

    public int Days { get; set; } = 30;
}

/// <summary>
/// Purges delivery bookkeeping and expired export files. Undelivered and dead-lettered messages stay
/// until someone acts on them; audit entries are never purged.
/// </summary>
public sealed class DataRetention(AppDbContext db, TimeProvider clock, IOptions<RetentionOptions> options)
{
    public async Task PurgeAsync(CancellationToken cancel = default)
    {
        var cutoff = clock.GetUtcNow().ToUniversalTime().AddDays(-options.Value.Days);

        await db.OutboxMessages
            .Where(m => m.ProcessedAt < cutoff && m.DeadLetteredAt == null)
            .ExecuteDeleteAsync(cancel);
        await db.ProcessedEvents
            .Where(e => e.ProcessedAt < cutoff)
            .ExecuteDeleteAsync(cancel);

        var exportCutoff = clock.GetUtcNow().ToUniversalTime() - AuditExportJob.ContentRetention;
        await db.AuditExportJobs
            .Where(j => j.Status == AuditExportStatus.Completed && j.CompletedAt < exportCutoff)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(j => j.Status, AuditExportStatus.Expired)
                    .SetProperty(j => j.Content, (string?)null),
                cancel);
    }
}
