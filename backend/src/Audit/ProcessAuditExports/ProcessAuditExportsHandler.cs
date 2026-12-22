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
    public async Task<Result<ProcessAuditExportsResponse, Failure>> HandleAsync(CancellationToken cancel = default)
    {
        var pending = await jobs.GetPendingAsync(cancel);
        foreach (var job in pending)
        {
            var matches = await entries.ListAsync(
                new AuditFilter(job.TenantId, job.TimeFrom, job.TimeTo), cancel);
            job.Complete(AuditExportFormatter.Format(job.Format, matches), clock.GetUtcNow());
            await jobs.SaveChangesAsync(cancel);

            // 先存檔再通知：收到通知時一定下載得到。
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

        return new ProcessAuditExportsResponse(pending.Count);
    }
}
