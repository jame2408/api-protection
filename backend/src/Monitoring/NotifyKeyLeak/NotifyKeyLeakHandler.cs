using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.Monitoring.TrackKeyLifecycle;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.NotifyKeyLeak;

/// <summary>Tells Security Admin and the key's Consumer that a key was found leaked.</summary>
public class NotifyKeyLeakHandler(
    IUsageBaselineRepository repository,
    INotificationSender notificationSender,
    TimeProvider clock
) : INotifyKeyLeakHandler
{
    private const string KeyLeakNotificationRequested = "KeyLeakNotificationRequested";

    public async Task<Result<NotifyKeyLeakResponse, Failure>> HandleAsync(
        DomainEventEnvelope envelope, CancellationToken cancel = default)
    {
        // 投遞至少一次：以 eventId 去重。
        if (envelope.EventType != KeyLeakNotificationRequested
            || await repository.IsEventProcessedAsync(envelope.EventId, cancel))
        {
            return new NotifyKeyLeakResponse(Notified: false);
        }

        if (envelope.TenantId is not { Length: > 0 } tenantId)
            return FailureProvider.CreateFailure(TrackKeyLifecycleFailureCodes.TenantIdMissing);

        // 加欄位之前寫入的事件沒有 consumerId。
        var consumerId = envelope.Payload.TryGetProperty("consumerId", out var value) ? value.GetString() : null;
        foreach (var recipientRole in (string[])["SecurityAdmin", "Consumer"])
        {
            await notificationSender.SendAsync(
                NotificationFor(tenantId, envelope.AggregateId, consumerId, recipientRole), cancel);
        }

        // 送出後才記為已處理：中途失敗時寧可重送，不可漏送。
        repository.MarkEventProcessed(envelope.EventId, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new NotifyKeyLeakResponse(Notified: true);
    }

    private static Notification NotificationFor(
        string tenantId, string keyId, string? consumerId, string recipientRole)
    {
        var data = new Dictionary<string, string>
        {
            ["keyId"] = keyId,
            ["severity"] = "Critical",
            ["recipientRole"] = recipientRole,
        };
        if (consumerId is not null)
            data["consumerId"] = consumerId;

        return new Notification(
            tenantId,
            "API key leaked",
            $"Key {keyId} was found in a public location and has been revoked. Issue a replacement key.",
            data);
    }
}
