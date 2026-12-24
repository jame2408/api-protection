using ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Production trigger of the security event alerts.</summary>
public sealed class SecurityAlertBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<SecurityAlertBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.SecurityAlertInterval, logger)
{
    protected override Task RunOnceAsync(CancellationToken cancel)
        => RunJobAsync(
            "security alerts",
            async services =>
            {
                var result = await services.GetRequiredService<IEvaluateSecurityAlertsHandler>().HandleAsync(cancel);
                if (result.IsFailure)
                {
                    logger.LogError("Security alert round failed: {Code}", result.Error.Code);
                    return;
                }

                foreach (var error in result.Value.Errors)
                    logger.LogError(error, "A security alert rule could not be evaluated");
                foreach (var warning in result.Value.Warnings)
                    logger.LogWarning("Security alert limit reached: {Warning}", warning);
            },
            cancel);
}
