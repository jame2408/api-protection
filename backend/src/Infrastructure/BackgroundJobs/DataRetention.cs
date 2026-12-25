using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Configuration section "Retention".</summary>
public sealed class RetentionOptions
{
    public const string SectionName = "Retention";

    public int Days { get; set; } = 30;

    /// <summary>Dead letters nothing will retry any more, counted from when they were dead-lettered.</summary>
    public int AbandonedDays { get; set; } = 90;
}

/// <summary>
/// Purges delivery bookkeeping and expired export files. Messages still awaiting delivery stay;
/// abandoned ones are kept longer for someone to act on. Audit entries, and security events with the
/// resolved alerts and finished export jobs, are kept as long as their platform settings say. Also
/// resolves security event alerts that went quiet.
/// </summary>
public sealed class DataRetention(
    AppDbContext db, TimeProvider clock, IOptions<RetentionOptions> options, IPlatformSettingsReader settings)
{
    private const int DeleteBatchSize = 5000;

    // 早已超過任何權杖的效期。
    private static readonly TimeSpan SignOutRetention = TimeSpan.FromDays(365);

    public async Task PurgeAsync(CancellationToken cancel = default)
    {
        var cutoff = clock.GetUtcNow().ToUniversalTime().AddDays(-options.Value.Days);

        await db.OutboxMessages
            .Where(m => m.ProcessedAt < cutoff)
            .ExecuteDeleteAsync(cancel);
        var abandonedCutoff = clock.GetUtcNow().ToUniversalTime().AddDays(-options.Value.AbandonedDays);
        await db.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.DeadLetteredAt < abandonedCutoff
                        && m.LastError != null && m.LastError.StartsWith(OutboxRelay.AbandonedPrefix))
            .ExecuteDeleteAsync(cancel);
        await db.ProcessedEvents
            .Where(e => e.ProcessedAt < cutoff)
            .ExecuteDeleteAsync(cancel);
        var signOutCutoff = clock.GetUtcNow().ToUniversalTime() - SignOutRetention;
        await db.UserSignOuts
            .Where(u => u.RevokedBefore < signOutCutoff)
            .ExecuteDeleteAsync(cancel);

        var exportCutoff = clock.GetUtcNow().ToUniversalTime() - AuditExportJob.ContentRetention;
        await db.AuditExportJobs
            .Where(j => j.Status == AuditExportStatus.Completed && j.CompletedAt < exportCutoff)
            .ExecuteUpdateAsync(set => set.SetProperty(j => j.Status, AuditExportStatus.Expired), cancel);
        // 先標記再刪：中途中斷時下一輪會補刪。另清掉行程中斷而留下、不屬於結果的檔案。
        await db.AuditExportChunks
            .Where(c => db.AuditExportJobs.Any(j => j.Id == c.JobId
                && (j.Status == AuditExportStatus.Expired
                    || (j.Status != AuditExportStatus.Processing && j.FileId != c.FileId))))
            .ExecuteDeleteAsync(cancel);

        var current = await settings.ReadAsync(cancel);
        var retentionDays = current.SecurityEventRetentionDays;
        var eventCutoff = clock.GetUtcNow().ToUniversalTime().AddDays(-retentionDays);
        // 分批刪除：被灌爆後的一次清理不能鎖住整張表或撐爆單一交易。
        while (await db.SecurityEvents
            .Where(e => e.FirstSeenAt < eventCutoff)
            .OrderBy(e => e.FirstSeenAt)
            .Take(DeleteBatchSize)
            .ExecuteDeleteAsync(cancel) == DeleteBatchSize)
        {
        }

        var now = clock.GetUtcNow().ToUniversalTime();
        var idleCutoff = now - SecurityEventAlert.IdleLimit;
        await db.SecurityEventAlerts
            .Where(a => a.Status != AlertStatus.Resolved && a.LastSeenAt < idleCutoff)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(a => a.Status, AlertStatus.Resolved)
                    .SetProperty(a => a.ResolvedBy, SecurityEventAlert.SystemResolver)
                    .SetProperty(a => a.Resolution, SecurityEventAlert.IdleResolution)
                    .SetProperty(a => a.ResolvedAt, now)
                    .SetProperty(a => a.NotificationPending, false),
                cancel);

        // 未結案的告警不在此刪除。
        while (await db.SecurityEventAlerts
            .Where(a => a.Status == AlertStatus.Resolved && a.ResolvedAt < eventCutoff)
            .OrderBy(a => a.ResolvedAt)
            .Take(DeleteBatchSize)
            .ExecuteDeleteAsync(cancel) == DeleteBatchSize)
        {
        }

        while (await db.SecurityAlerts
            .Where(a => a.Status == AlertStatus.Resolved && a.ResolvedAt < eventCutoff)
            .OrderBy(a => a.ResolvedAt)
            .Take(DeleteBatchSize)
            .ExecuteDeleteAsync(cancel) == DeleteBatchSize)
        {
        }

        // 完成的工作要先在上面轉為過期（內容刪掉）才輪得到這裡。
        await db.AuditExportJobs
            .Where(j => (j.Status == AuditExportStatus.Expired || j.Status == AuditExportStatus.Failed)
                        && j.CreatedAt < eventCutoff
                        && !db.AuditExportChunks.Any(c => c.JobId == j.Id))
            .ExecuteDeleteAsync(cancel);

        await PurgeAuditEntriesAsync(current.AuditRetentionDays, cancel);
    }

    // 稽核表只能經由資料庫函式刪除（migration AddAuditRetention）；它分批刪、自己留下 AUDIT_PURGED。
    private async Task PurgeAuditEntriesAsync(int retentionDays, CancellationToken cancel)
    {
        // 切到整日：同一天內重跑是同一個截止時間，只留一筆紀錄。
        var cutoff = new DateTimeOffset(
            clock.GetUtcNow().UtcDateTime.Date.AddDays(-retentionDays), TimeSpan.Zero);
        var hours = retentionDays * 24;
        // 與資料庫時間取較早者：應用程式主機的時鐘跑快時，不會提早刪除。
        while (await db.Database
            .SqlQuery<long>(
                $"""
                 SELECT purge_audit_entries(LEAST(
                     {cutoff}, date_trunc('day', now() - make_interval(hours => {hours}), 'UTC'))) AS "Value"
                 """)
            .SingleAsync(cancel) > 0)
        {
        }
    }
}
