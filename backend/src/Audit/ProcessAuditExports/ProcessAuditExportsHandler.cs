using System.Globalization;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Audit.ProcessAuditExports;

/// <summary>System job: produces the file of every pending export and announces it.</summary>
public class ProcessAuditExportsHandler(
    IAuditExportJobRepository jobs,
    IAuditEntryRepository entries,
    INotificationSender notifications,
    TimeProvider clock) : IProcessAuditExportsHandler
{
    public const int MaxAttempts = 3;

    /// <summary>The file is built in memory and stored in one row, so a single export is bounded.</summary>
    public const int MaxEntries = 100_000;

    public async Task<Result<ProcessAuditExportsResponse, Failure>> HandleAsync(CancellationToken cancel = default)
    {
        var completed = 0;
        var failed = 0;
        foreach (var id in Interleave(await jobs.GetPendingAsync(cancel)))
        {
            var job = await ProduceAsync(id, cancel);
            if (job?.Status == AuditExportStatus.Failed)
                failed++;
            if (job?.Status != AuditExportStatus.Completed)
                continue;

            completed++;
            await AnnounceAsync(job, cancel);
        }

        return new ProcessAuditExportsResponse(completed, failed);
    }

    // 各租戶先各處理一筆再處理下一筆，單一租戶的大量工作不會餓死其他租戶。
    private static IEnumerable<Guid> Interleave(IReadOnlyList<PendingAuditExport> pending) => pending
        .GroupBy(job => job.TenantId)
        .SelectMany(tenant => tenant.Select((job, round) => (job.Id, Round: round)))
        .OrderBy(job => job.Round)
        .Select(job => job.Id);

    /// <returns>Null when another instance already finished the job.</returns>
    private async Task<AuditExportJob?> ProduceAsync(Guid id, CancellationToken cancel)
    {
        var job = await jobs.ReloadAsync(id, cancel);
        if (job is not { Status: AuditExportStatus.Processing })
            return null;

        try
        {
            var matches = await entries.ListAsync(
                new AuditFilter(job.TenantId, job.TimeFrom, job.TimeTo), MaxEntries + 1, cancel);
            if (matches.Count > MaxEntries)
            {
                job.Fail(
                    $"The export exceeds {MaxEntries.ToString(CultureInfo.InvariantCulture)} entries; "
                    + "narrow the time range.",
                    clock.GetUtcNow());
            }
            else
            {
                job.Complete(AuditExportFormatter.Format(job.Format, matches), clock.GetUtcNow());
            }

            await jobs.SaveChangesAsync(cancel);
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            // 單一工作的失敗不得擋住後面的工作；只記例外型別，訊息可能含內部細節。
            job = await jobs.ReloadAsync(id, cancel);
            if (job is not { Status: AuditExportStatus.Processing })
                return null;

            job.RecordFailedAttempt(
                MaxAttempts, $"The export could not be produced ({ex.GetType().Name}).", clock.GetUtcNow());
            await jobs.SaveChangesAsync(cancel);
        }

        return job;
    }

    // 先存檔再通知：收到通知時一定下載得到。通知送不出去由 sender 記錄，不影響匯出。
    private async Task AnnounceAsync(AuditExportJob job, CancellationToken cancel)
    {
        var downloadPath = AuditExportIds.DownloadPath(job.TenantId, job.Id);

        await notifications.SendAsync(
            new Notification(
                job.TenantId,
                "Audit log export completed",
                $"Download from {downloadPath}",
                new Dictionary<string, string>
                {
                    ["exportId"] = AuditExportIds.Format(job.Id),
                    ["downloadPath"] = downloadPath,
                    ["requestedBy"] = job.RequestedBy,
                }),
            cancel);
    }
}
