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
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(10);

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
        async services =>
        {
            // 已從佇列取出的事件只在記憶體裡：關機不中斷寫入，只以時間為限。
            using var timeout = new CancellationTokenSource(FlushTimeout);
            await services.GetRequiredService<SecurityEventWriter>().FlushAsync(timeout.Token);
        },
        cancel,
        exclusive: false);
}
