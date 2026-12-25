using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

public sealed class OutboxRelayBackgroundService(
    IServiceScopeFactory scopeFactory,
    IBusControl bus,
    IOptions<BackgroundJobOptions> options,
    ILogger<OutboxRelayBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.OutboxRelayInterval, logger)
{
    protected override async Task RunOnceAsync(CancellationToken cancel)
    {
        // 在 bus 檢查之前：broker 停擺正是最需要知道事件卡了多久的時候。
        await RunJobAsync(
            "outbox statistics",
            services => services.GetRequiredService<OutboxStatistics>()
                .RefreshIfDueAsync(services.GetRequiredService<AppDbContext>(), cancel),
            cancel,
            exclusive: false);

        // bus 未就緒時不嘗試：broker 停擺不該耗掉重試次數把事件推進死信；
        // 啟動初期佇列尚未宣告就發佈，訊息也會直接被丟棄。
        if (bus.CheckHealth().Status != BusHealthStatus.Healthy)
            return;

        await RunJobAsync(
            "outbox relay",
            services => services.GetRequiredService<OutboxRelay>().RelayPendingAsync(cancel),
            cancel,
            exclusive: false);
    }
}
