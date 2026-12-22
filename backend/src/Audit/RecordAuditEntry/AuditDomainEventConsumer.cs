using ApiKeyManagement.SharedKernel.Contracts.Events;
using MassTransit;

namespace ApiKeyManagement.Audit.RecordAuditEntry;

/// <summary>ADR-032 §3: adapter only.</summary>
public sealed class AuditDomainEventConsumer(IRecordAuditEntryHandler handler) : IConsumer<DomainEventEnvelope>
{
    public async Task Consume(ConsumeContext<DomainEventEnvelope> context)
    {
        var result = await handler.HandleAsync(context.Message, context.CancellationToken);
        if (result.IsFailure)
        {
            // 傳輸邊界：丟例外是讓 MassTransit 重試、最後移入 _error 佇列的唯一方式。
            throw new InvalidOperationException(
                $"Audit rejected event {context.Message.EventId}: {result.Error.Code}");
        }
    }
}
