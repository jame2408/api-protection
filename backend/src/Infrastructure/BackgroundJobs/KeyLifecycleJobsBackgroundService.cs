using ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;
using ApiKeyManagement.KeyLifecycle.ExpireKey;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Production trigger of the expiry scan and the grace-period scan.</summary>
public sealed class KeyLifecycleJobsBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<KeyLifecycleJobsBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.KeyLifecycleInterval, logger)
{
    protected override async Task RunOnceAsync(CancellationToken cancel)
    {
        await RunJobAsync(
            "key expiry scan",
            async services =>
            {
                var result = await services.GetRequiredService<IExpireKeyScanHandler>().HandleAsync(cancel);
                if (result.IsFailure)
                    logger.LogError("Key expiry scan failed: {Code}", result.Error.Code);
                else
                    LogConflicts("Key expiry scan", result.Value.ConflictedKeyIds);
            },
            cancel);

        await RunJobAsync(
            "grace period scan",
            async services =>
            {
                var result = await services.GetRequiredService<ICompleteGracePeriodScanHandler>()
                    .HandleAsync(cancel);
                if (result.IsFailure)
                    logger.LogError("Grace period scan failed: {Code}", result.Error.Code);
                else
                    LogConflicts("Grace period scan", result.Value.ConflictedKeyIds);
            },
            cancel);
    }

    private void LogConflicts(string job, IReadOnlyList<Guid> keyIds)
    {
        foreach (var keyId in keyIds)
            logger.LogWarning("{Job} left key {KeyId} for the next round: write conflict", job, keyId);
    }
}
