using ApiKeyManagement.Infrastructure.Messaging;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiKeyManagement.Infrastructure.BackgroundJobs;

/// <summary>Gives dead-lettered outbox rows another chance, apart from the normal queue.</summary>
public sealed class DeadLetterRetryBackgroundService(
    IServiceScopeFactory scopeFactory,
    IBusControl bus,
    IOptions<BackgroundJobOptions> options,
    ILogger<DeadLetterRetryBackgroundService> logger)
    : PollingBackgroundService(scopeFactory, options.Value.DeadLetterRetryInterval, logger)
{
    protected override Task RunOnceAsync(CancellationToken cancel)
    {
        // 與 relay 同理：broker 不可用時不嘗試。
        if (bus.CheckHealth().Status != BusHealthStatus.Healthy)
            return Task.CompletedTask;

        return RunJobAsync(
            "outbox dead letter retry",
            services => services.GetRequiredService<OutboxRelay>().RetryDeadLettersAsync(cancel),
            cancel);
    }
}
