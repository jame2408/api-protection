using System.Text.Json;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Messaging;

/// <summary>
/// ADR-032 §2: the only publisher of <see cref="DomainEventEnvelope"/>. Delivery is at least once;
/// consumers deduplicate on the event id.
/// </summary>
public sealed class OutboxRelay(
    AppDbContext db,
    IPublishEndpoint publisher,
    TimeProvider clock,
    ILogger<OutboxRelay> logger)
{
    public const int MaxAttempts = 5;
    private const int BatchSize = 100;
    private const int MaxErrorLength = 2000;

    // broker 無回應時 Publish 會一直等；逾時視為一次失敗，避免交易與列鎖懸著。
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    /// <returns>Number of events published in this pass.</returns>
    public async Task<int> RelayPendingAsync(CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var pending = await db.OutboxMessages
            .FromSql(
                $"""
                SELECT * FROM "OutboxMessages"
                WHERE "ProcessedAt" IS NULL AND "DeadLetteredAt" IS NULL
                ORDER BY "Sequence"
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancel);

        var published = 0;
        foreach (var message in pending)
        {
            try
            {
                await PublishAsync(message, cancel);
            }
            catch (Exception ex) when (!cancel.IsCancellationRequested)
            {
                RecordFailure(message, ex);
                // 停止整批以保序（integration spec §7.3）。
                break;
            }

            message.ProcessedAt = clock.GetUtcNow();
            published++;
        }

        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);

        return published;
    }

    public static DomainEventEnvelope ToEnvelope(OutboxMessage message) => new(
        message.EventId,
        message.EventType,
        message.AggregateId,
        message.AggregateType ?? string.Empty,
        message.TenantId,
        message.OccurredAt,
        message.Sequence,
        // 信封上線前寫入的列沒有下列欄位。
        message.CorrelationId ?? message.EventId,
        message.CausationId,
        Read<EventActor>(message.Actor) ?? EventActor.System,
        Read<EventContext>(message.Context) ?? EventContext.None,
        JsonSerializer.Deserialize<JsonElement>(message.Payload));

    private static T? Read<T>(string? json) where T : class =>
        json is null ? null : JsonSerializer.Deserialize<T>(json, AppDbContext.OutboxPayloadOptions);

    private async Task PublishAsync(OutboxMessage message, CancellationToken cancel)
    {
        var envelope = ToEnvelope(message);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(PublishTimeout);

        await publisher.Publish(
            envelope,
            context =>
            {
                context.MessageId = envelope.EventId;
                context.CorrelationId = envelope.CorrelationId;
            },
            timeout.Token);
    }

    private void RecordFailure(OutboxMessage message, Exception exception)
    {
        message.Attempts++;
        message.LastError = exception.Message[..Math.Min(exception.Message.Length, MaxErrorLength)];
        if (message.Attempts < MaxAttempts)
        {
            logger.LogWarning(
                exception,
                "Publishing {EventType} {EventId} failed (attempt {Attempts})",
                message.EventType, message.EventId, message.Attempts);
            return;
        }

        message.DeadLetteredAt = clock.GetUtcNow();
        logger.LogError(
            exception,
            "Dead-lettered {EventType} {EventId} after {Attempts} publish attempts",
            message.EventType, message.EventId, message.Attempts);
    }
}
