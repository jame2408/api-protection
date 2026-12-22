using ApiKeyManagement.Monitoring.EvaluateDetectionRules;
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
    protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
        "detection",
        async services =>
        {
            var result = await services.GetRequiredService<IEvaluateDetectionRulesHandler>().HandleAsync(cancel);
            if (result.IsFailure)
                logger.LogError("Detection round failed: {Code}", result.Error.Code);
        },
        cancel);
}
