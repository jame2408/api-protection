using ApiKeyManagement.Monitoring.CalculateUsageBaselines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Production trigger of the baseline calculation.</summary>
public sealed class UsageBaselineBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<UsageBaselineBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.BaselineCalculationInterval, logger)
{
    protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
        "usage baseline",
        async services =>
        {
            var result = await services.GetRequiredService<ICalculateUsageBaselinesHandler>().HandleAsync(cancel);
            if (result.IsFailure)
                logger.LogError("Baseline calculation failed: {Code}", result.Error.Code);
        },
        cancel);
}
