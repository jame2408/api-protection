using System.Text;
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
    public const long AdvisoryLockKey = 0x4F7574626F78; // "Outbox"

    /// <summary>Larger payloads are dead-lettered without a publish attempt.</summary>
    public const int MaxPayloadBytes = 8 * 1024 * 1024;

    /// <summary>A <see cref="OutboxMessage.LastError"/> starting with this is never retried again.</summary>
    public const string AbandonedPrefix = "[abandoned] ";

    private static readonly TimeSpan DeadLetterRetryPeriod = TimeSpan.FromDays(7);
    private const int BatchSize = 100;
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(10);
    private const int MaxErrorLength = 2000;

    // broker 無回應時 Publish 會一直等；逾時視為一次失敗，避免交易與列鎖懸著。
    private static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);

    /// <returns>Number of events published in this pass.</returns>
    public async Task<int> RelayPendingAsync(CancellationToken cancel = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // 多實例保序：同一時間只讓一個實例發佈，鎖隨交易結束釋放。
        var isSolePublisher = await db.Database
            .SqlQuery<bool>($"""SELECT pg_try_advisory_xact_lock({AdvisoryLockKey}) AS "Value" """)
            .SingleAsync(cancel);
        if (!isSolePublisher)
            return 0;

        var pending = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.DeadLetteredAt == null)
            .OrderBy(m => m.Sequence)
            .Take(BatchSize)
            .ToListAsync(cancel);

        var published = 0;
        foreach (var message in pending)
        {
            // 永遠送不出去的列不得讓隊首退避，直接移出佇列。
            if (IsOversized(message))
            {
                RejectOversized(message);
                continue;
            }

            // 退避中的列擋住其後的列，才不會越序。
            if (message.NextAttemptAt > clock.GetUtcNow())
                break;

            try
            {
                await PublishAsync(message, cancel);
            }
            catch (Exception ex) when (!cancel.IsCancellationRequested)
            {
                RecordFailure(message, ex);
                // 停止整批以保序：同一 aggregate 的事件要照順序發佈（ADR-032）。
                break;
            }

            message.ProcessedAt = clock.GetUtcNow();
            published++;
        }

        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);

        return published;
    }

    /// <summary>
    /// One publish attempt for every dead-lettered row, each saved on its own so that a failing row
    /// holds nothing back. Rows older than seven days are given up.
    /// </summary>
    /// <returns>Number of events published in this pass.</returns>
    public async Task<int> RetryDeadLettersAsync(CancellationToken cancel = default)
    {
        var cutoff = clock.GetUtcNow() - DeadLetterRetryPeriod;
        var published = 0;
        var after = 0L;
        while (true)
        {
            var batch = await db.OutboxMessages
                .Where(m => m.ProcessedAt == null && m.DeadLetteredAt != null && m.Sequence > after
                            && (m.LastError == null || !m.LastError.StartsWith(AbandonedPrefix)))
                .OrderBy(m => m.Sequence)
                .Take(BatchSize)
                .ToListAsync(cancel);
            if (batch.Count == 0)
                return published;

            foreach (var message in batch)
            {
                if (message.DeadLetteredAt <= cutoff)
                    Abandon(message);
                else if (await TryRepublishAsync(message, cancel))
                    published++;

                await db.SaveChangesAsync(cancel);
            }

            after = batch[^1].Sequence;
        }
    }

    private async Task<bool> TryRepublishAsync(OutboxMessage message, CancellationToken cancel)
    {
        try
        {
            await PublishAsync(message, cancel);
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            message.Attempts++;
            message.LastError = Truncate(ex.Message);
            logger.LogWarning(
                ex,
                "Retrying dead-lettered {EventType} {EventId} failed (attempt {Attempts})",
                message.EventType, message.EventId, message.Attempts);
            return false;
        }

        message.ProcessedAt = clock.GetUtcNow();

        return true;
    }

    private void Abandon(OutboxMessage message)
    {
        message.LastError = Truncate(AbandonedPrefix + message.LastError);
        logger.LogError(
            "Gave up on dead-lettered {EventType} {EventId} after {Days} days",
            message.EventType, message.EventId, DeadLetterRetryPeriod.Days);
    }

    private static string Truncate(string error) => error[..Math.Min(error.Length, MaxErrorLength)];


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

    private static bool IsOversized(OutboxMessage message)
        => Encoding.UTF8.GetByteCount(message.Payload) > MaxPayloadBytes;

    private void RejectOversized(OutboxMessage message)
    {
        message.DeadLetteredAt = clock.GetUtcNow();
        message.LastError = $"{AbandonedPrefix}Payload exceeds the {MaxPayloadBytes}-byte limit";
        logger.LogError(
            "Dead-lettered {EventType} {EventId}: payload exceeds {Limit} bytes",
            message.EventType, message.EventId, MaxPayloadBytes);
    }

    private void RecordFailure(OutboxMessage message, Exception exception)
    {
        message.Attempts++;
        message.LastError = Truncate(exception.Message);
        if (message.Attempts < MaxAttempts)
        {
            // 10、20、40、80 秒：短暫的 broker 故障不會在幾秒內耗盡次數。
            message.NextAttemptAt = clock.GetUtcNow() + FirstRetryDelay * Math.Pow(2, message.Attempts - 1);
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
