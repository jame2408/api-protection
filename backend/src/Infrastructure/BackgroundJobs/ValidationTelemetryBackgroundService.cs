using ApiKeyManagement.Infrastructure.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Writes buffered validation telemetry in batches.</summary>
public sealed class ValidationTelemetryBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<ValidationTelemetryBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.TelemetryFlushInterval, logger)
{
    protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
        "validation telemetry",
        services => services.GetRequiredService<ValidationTelemetryWriter>().FlushAsync(cancel),
        cancel,
        exclusive: false);
}
