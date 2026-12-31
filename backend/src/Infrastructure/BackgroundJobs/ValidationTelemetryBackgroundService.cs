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
    private readonly CancellationTokenSource _abandon = new();

    /// <summary>How long stopping may keep writing; what is left after it is dropped.</summary>
    public TimeSpan ShutdownBudget { get; init; } = TimeSpan.FromSeconds(10);

#pragma warning disable CA1725 // 本專案的取消權杖一律命名 cancel。
    public override async Task StopAsync(CancellationToken cancel)
#pragma warning restore CA1725
    {
        // 從收到停止訊號起算：寫到一半的那一批與還在佇列裡的共用這段時間。
        _abandon.CancelAfter(ShutdownBudget);
        await base.StopAsync(cancel);
        await RunOnceAsync(_abandon.Token);
    }

    public override void Dispose()
    {
        _abandon.Dispose();
        base.Dispose();
    }

    protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
        "validation telemetry",
        services => services.GetRequiredService<ValidationTelemetryWriter>().FlushAsync(cancel, _abandon.Token),
        cancel,
        exclusive: false);
}
