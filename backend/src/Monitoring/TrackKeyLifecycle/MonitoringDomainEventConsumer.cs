using ApiKeyManagement.Monitoring.NotifyKeyLeak;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;
using MassTransit;

namespace ApiKeyManagement.Monitoring.TrackKeyLifecycle;

/// <summary>ADR-032 §3: adapter only.</summary>
public sealed class MonitoringDomainEventConsumer(
    ITrackKeyLifecycleHandler lifecycleHandler,
    INotifyKeyLeakHandler leakHandler)
    : IConsumer<DomainEventEnvelope>
{
    public async Task Consume(ConsumeContext<DomainEventEnvelope> context)
    {
        var tracked = await lifecycleHandler.HandleAsync(context.Message, context.CancellationToken);
        Ensure(tracked.IsFailure ? tracked.Error : null, context.Message);

        var notified = await leakHandler.HandleAsync(context.Message, context.CancellationToken);
        Ensure(notified.IsFailure ? notified.Error : null, context.Message);
    }

    private static void Ensure(Failure? failure, DomainEventEnvelope message)
    {
        if (failure is not null)
        {
            // 傳輸邊界：丟例外是讓 MassTransit 重試、最後移入 _error 佇列的唯一方式。
            throw new InvalidOperationException(
                $"Monitoring rejected event {message.EventId}: {failure.Code}");
        }
    }
}
