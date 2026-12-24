using ApiKeyManagement.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Writes buffered security events in batches.</summary>
public sealed class SecurityEventBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BackgroundJobOptions> options,
    ILogger<SecurityEventBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.SecurityEventFlushInterval, logger)
{
#pragma warning disable CA1725 // 本專案的取消權杖一律命名 cancel。
    public override async Task StopAsync(CancellationToken cancel)
#pragma warning restore CA1725
    {
        await base.StopAsync(cancel);
        // 滾動更新時不丟最後幾秒的紀錄。
        await RunOnceAsync(cancel);
    }

    protected override Task RunOnceAsync(CancellationToken cancel) => RunJobAsync(
        "security events",
        services => services.GetRequiredService<SecurityEventWriter>().FlushAsync(cancel),
        cancel,
        exclusive: false);
}
