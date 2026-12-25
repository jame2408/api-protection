using System.Diagnostics;
using ApiKeyManagement.Audit.Domain;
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
}

/// <summary>
/// Purges delivery bookkeeping and expired export files. An event that never reached the broker stays,
/// abandoned or not: every domain event belongs to the audit log. Audit entries, and security events
/// with the resolved alerts, finished lock requests and export jobs, are kept as long as their platform
/// settings say.
/// Also resolves security event alerts that went quiet.
/// </summary>
public sealed class DataRetention(
    AppDbContext db, TimeProvider clock, IOptions<RetentionOptions> options, IPlatformSettingsReader settings)
{
    // 與 purge_audit_entries 一次刪除的筆數相同。
    private const int DeleteBatchSize = 5000;

    /// <summary>The pause after a batch, as a multiple of the time the batch took.</summary>
    private const int RestPerBatch = 3;

    /// <summary>
    /// The pause is at least this long, which caps the rate: faster, the deletes write more than the disk
    /// absorbs, and every connection of the pool ends up waiting for it, validation included.
    /// </summary>
    private static readonly TimeSpan MinimumRest = TimeSpan.FromSeconds(1);

    // 比人員權杖可接受的最長年齡多留一點：登出時刻後 60 秒內簽發的也算，清理端與驗證端的時鐘也可能不同。
    private static readonly TimeSpan SignOutRetention = SignOutPolicy.MaxTokenAge + TimeSpan.FromMinutes(2);

    public async Task PurgeAsync(CancellationToken cancel = default)
    {
        var cutoff = clock.GetUtcNow().ToUniversalTime().AddDays(-options.Value.Days);

        await db.OutboxMessages
            .Where(m => m.ProcessedAt < cutoff)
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
        await DeleteInBatchesAsync(
            () => db.SecurityEvents
                .Where(e => e.FirstSeenAt < eventCutoff)
                .OrderBy(e => e.FirstSeenAt)
                .Take(DeleteBatchSize)
                .ExecuteDeleteAsync(cancel),
            cancel);

        await db.LockRequestDeadLetters
            .Where(d => d.CompletedAt < eventCutoff)
            .ExecuteDeleteAsync(cancel);
        // 還沒鎖成的要求不能丟（金鑰仍待鎖定）；到期只清掉帶來源位址的佐證。
        await db.LockRequestDeadLetters
            .Where(d => d.CompletedAt == null && d.CreatedAt < eventCutoff)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.Evidence, "{}"), cancel);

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
        await DeleteInBatchesAsync(
            () => db.SecurityEventAlerts
                .Where(a => a.Status == AlertStatus.Resolved && a.ResolvedAt < eventCutoff)
                .OrderBy(a => a.ResolvedAt)
                .Take(DeleteBatchSize)
                .ExecuteDeleteAsync(cancel),
            cancel);
        await DeleteInBatchesAsync(
            () => db.SecurityAlerts
                .Where(a => a.Status == AlertStatus.Resolved && a.ResolvedAt < eventCutoff)
                .OrderBy(a => a.ResolvedAt)
                .Take(DeleteBatchSize)
                .ExecuteDeleteAsync(cancel),
            cancel);

        // 完成的工作要先在上面轉為過期（內容刪掉）才輪得到這裡。
        await db.AuditExportJobs
            .Where(j => (j.Status == AuditExportStatus.Expired || j.Status == AuditExportStatus.Failed)
                        && j.CreatedAt < eventCutoff
                        && !db.AuditExportChunks.Any(c => c.JobId == j.Id))
            .ExecuteDeleteAsync(cancel);

        await PurgeAuditEntriesAsync(current.AuditRetentionDays, cancel);
    }

    /// <summary>
    /// Deletes until a batch comes back short. One statement for everything would lock the table and swell
    /// one transaction; batches without a pause slow validation down.
    /// </summary>
    private static async Task DeleteInBatchesAsync(Func<Task<int>> deleteBatch, CancellationToken cancel)
    {
        while (true)
        {
            var started = Stopwatch.GetTimestamp();
            if (await deleteBatch() < DeleteBatchSize)
                return;

            // 休息時間跟著每批的耗時走：資料庫越忙，讓得越多。
            var rest = Stopwatch.GetElapsedTime(started) * RestPerBatch;
            await Task.Delay(rest > MinimumRest ? rest : MinimumRest, cancel);
        }
    }

    // 稽核表只能經由資料庫函式刪除（migration AddAuditRetention）；它分批刪、自己留下 AUDIT_PURGED。
    private async Task PurgeAuditEntriesAsync(int retentionDays, CancellationToken cancel)
    {
        // 切到整日：同一天內重跑是同一個截止時間，只留一筆紀錄。
        var cutoff = new DateTimeOffset(
            clock.GetUtcNow().UtcDateTime.Date.AddDays(-retentionDays), TimeSpan.Zero);
        var hours = retentionDays * 24;
        // 與資料庫時間取較早者：應用程式主機的時鐘跑快時，不會提早刪除。
        await DeleteInBatchesAsync(
            () => db.Database
                .SqlQuery<int>(
                    $"""
                     SELECT purge_audit_entries(LEAST(
                         {cutoff}, date_trunc('day', now() - make_interval(hours => {hours}), 'UTC')))::int AS "Value"
                     """)
                .SingleAsync(cancel),
            cancel);
    }
}
