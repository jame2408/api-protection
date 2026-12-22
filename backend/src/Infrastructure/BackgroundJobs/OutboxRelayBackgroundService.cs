using ApiKeyManagement.Infrastructure.Messaging;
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
    protected override Task RunOnceAsync(CancellationToken cancel)
    {
        // bus 未就緒時不嘗試：broker 停擺不該耗掉重試次數把事件推進死信；
        // 啟動初期佇列尚未宣告就發佈，訊息也會直接被丟棄。
        if (bus.CheckHealth().Status != BusHealthStatus.Healthy)
            return Task.CompletedTask;

        return RunJobAsync(
            "outbox relay",
            services => services.GetRequiredService<OutboxRelay>().RelayPendingAsync(cancel),
            cancel,
            exclusive: false);
    }
}
