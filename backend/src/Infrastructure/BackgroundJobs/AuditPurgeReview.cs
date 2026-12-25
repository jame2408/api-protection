using System.Globalization;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>
/// The purge function accepts any cutoff at least a year old, so that whoever can call it can delete more
/// than the platform setting allows. Each purge leaves an entry that cannot be removed; this looks for one
/// that went further than the retention in force, and says so once.
/// </summary>
public sealed partial class AuditPurgeReview(
    AppDbContext db,
    IPlatformSettingsReader settings,
    INotificationSender notificationSender,
    TimeProvider clock,
    ILogger<AuditPurgeReview> logger)
{
    private const int Listed = 10;

    private sealed record Purge(Guid EventId, string Cutoff, DateTimeOffset OccurredAt);

    public async Task RunAsync(CancellationToken cancel = default)
    {
        var days = (await settings.ReadAsync(cancel)).AuditRetentionDays;
        var hours = days * 24;
        // 只看最近一次改動保留期限之後的清除：之前的是照舊設定做的。清除函式記的截止時間與寫入時間
        // 出自同一個資料庫時鐘，系統自己的清除一定不晚於「寫入時間減保留期限」。
        var purges = await db.Database
            .SqlQuery<Purge>(
                $"""
                 SELECT e."EventId", e."SnapshotAfter" ->> 'cutoff' AS "Cutoff", e."OccurredAt"
                 FROM "AuditEntries" e
                 WHERE e."TenantId" = 'platform' AND e."Action" = 'AUDIT_PURGED'
                     AND (e."SnapshotAfter" ->> 'cutoff')::timestamptz > e."OccurredAt" - make_interval(hours => {hours})
                     AND e."OccurredAt" > COALESCE((
                         SELECT max(c."OccurredAt") FROM "AuditEntries" c
                         WHERE c."TenantId" = 'platform' AND c."Action" = 'PLATFORM_SETTINGS_CHANGED'
                             AND c."SnapshotBefore" -> 'auditRetentionDays'
                                 IS DISTINCT FROM c."SnapshotAfter" -> 'auditRetentionDays'), '-infinity')
                     AND NOT EXISTS (SELECT 1 FROM "AuditPurgeReports" r WHERE r."EventId" = e."EventId")
                 """)
            .ToListAsync(cancel);
        if (purges.Count == 0)
            return;

        LogBeyondRetention(logger, purges.Count, days, purges.Max(p => p.Cutoff)!);
        // 沒有人收得到時不記為已通知：通道補上後仍要送一次。
        if (!notificationSender.ReachesPeople
            || !await notificationSender.SendAsync(Notice(purges, days), cancel))
        {
            return;
        }

        var now = clock.GetUtcNow().ToUniversalTime();
        db.AuditPurgeReports.AddRange(
            purges.Select(p => new AuditPurgeReport { EventId = p.EventId, ReportedAt = now }));
        await db.SaveChangesAsync(cancel);
    }

    private static Notification Notice(IReadOnlyList<Purge> purges, int days)
    {
        var listed = string.Concat(purges.OrderByDescending(p => p.OccurredAt).Take(Listed).Select(p => string.Create(
            CultureInfo.InvariantCulture,
            $"\n- {p.OccurredAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC，刪除 {p.Cutoff} 以前的紀錄")));

        return new Notification(
            SecurityAlertSettings.PlatformId,
            "稽核紀錄被清除到超過保留期限",
            $"有 {purges.Count} 次稽核清除超過目前設定的保留期限（{days} 天）。系統自己不會這樣做，請查是誰直接呼叫了清除函式。"
                + listed,
            new Dictionary<string, string>
            {
                ["type"] = "AUDIT_PURGE_OUTSIDE_RETENTION",
                ["severity"] = nameof(Severity.Critical),
                ["purgeCount"] = purges.Count.ToString(CultureInfo.InvariantCulture),
                ["recipientRole"] = "SecurityAdmin",
            });
    }

    [LoggerMessage(LogLevel.Error,
        "{Count} audit purges went beyond the retention of {Days} days (latest cutoff {Cutoff}); somebody called the purge function directly")]
    private static partial void LogBeyondRetention(ILogger logger, int count, int days, string cutoff);
}
