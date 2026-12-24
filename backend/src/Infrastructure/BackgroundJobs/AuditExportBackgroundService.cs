using ApiKeyManagement.Audit.ProcessAuditExports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Production trigger of the audit export job.</summary>
public sealed class AuditExportBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<AuditExportBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.AuditExportInterval, logger)
{
    protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
        "audit export",
        async services =>
        {
            var result = await services.GetRequiredService<IProcessAuditExportsHandler>().HandleAsync(cancel);
            if (result.IsFailure)
            {
                logger.LogError("Audit export failed: {Code}", result.Error.Code);
                return;
            }

            foreach (var error in result.Value.Errors)
                logger.LogError(error, "An audit export attempt failed");
            if (result.Value.Failed > 0)
                logger.LogError("Gave up {Count} audit export jobs", result.Value.Failed);
        },
        cancel);
}
