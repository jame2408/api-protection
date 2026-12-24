using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
using ApiKeyManagement.Monitoring.RetryLockDeadLetters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Production trigger of the detection engine.</summary>
public sealed class DetectionBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<DetectionBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.DetectionInterval, logger)
{
    protected override async Task RunOnceAsync(CancellationToken cancel)
    {
        await RunJobAsync(
            "detection",
            async services =>
            {
                var result = await services.GetRequiredService<IEvaluateDetectionRulesHandler>()
                    .HandleAsync(cancel);
                if (result.IsFailure)
                {
                    logger.LogError("Detection round failed: {Code}", result.Error.Code);
                    return;
                }

                foreach (var error in result.Value.Errors)
                    logger.LogError(error, "A detection rule could not be evaluated");
            },
            cancel);

        // 每輪都叫一次；哪些死信到期由 handler 依重試間隔判定。
        await RunJobAsync(
            "lock dead letter retry",
            async services =>
            {
                var result = await services.GetRequiredService<IRetryLockDeadLettersHandler>()
                    .HandleAsync(cancel);
                if (result.IsFailure)
                    logger.LogError("Lock dead letter retry failed: {Code}", result.Error.Code);
            },
            cancel);
    }
}
