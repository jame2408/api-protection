using ApiKeyManagement.KeyLifecycle.NotifyKeyHolders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Production trigger of the notices about keys.</summary>
public sealed class KeyNoticeBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<KeyNoticeBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.KeyNoticeInterval, logger)
{
    protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
        "key notices",
        async services =>
        {
            var result = await services.GetRequiredService<IKeyNoticeScanHandler>().HandleAsync(cancel);
            if (result.IsFailure)
                logger.LogError("Key notice scan failed: {Code}", result.Error.Code);
        },
        cancel);
}
