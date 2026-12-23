using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts.Events;
using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.TrackKeyLifecycle;

/// <summary>I4: key lifecycle events drive the usage baseline (monitoring-detection.md §5).</summary>
public class TrackKeyLifecycleHandler(
    IUsageBaselineRepository repository,
    TimeProvider clock
) : ITrackKeyLifecycleHandler
{
    private const string KeyCreated = "KeyCreated";

    private static readonly Dictionary<string, Action<UsageBaseline, DateTimeOffset>> Transitions = new(StringComparer.Ordinal)
    {
        ["KeyLocked"] = (baseline, at) => baseline.Pause(at),
        ["KeyUnlocked"] = (baseline, at) => baseline.Resume(at),
        ["KeyRevoked"] = (baseline, _) => baseline.Archive(),
        ["KeyExpired"] = (baseline, _) => baseline.Archive(),
        ["KeyGracePeriodExpired"] = (baseline, _) => baseline.Archive(),
    };

    public async Task<Result<TrackKeyLifecycleResponse, Failure>> HandleAsync(
        DomainEventEnvelope envelope, CancellationToken cancel = default)
    {
        // 投遞至少一次：以 eventId 去重。
        var transition = Transitions.GetValueOrDefault(envelope.EventType);
        if ((transition is null && envelope.EventType != KeyCreated)
            || await repository.IsEventProcessedAsync(envelope.EventId, cancel))
        {
            return new TrackKeyLifecycleResponse(Applied: false);
        }

        if (string.IsNullOrWhiteSpace(envelope.TenantId))
            return FailureProvider.CreateFailure(TrackKeyLifecycleFailureCodes.TenantIdMissing);

        var keyId = Guid.Parse(envelope.AggregateId);
        var occurredAt = envelope.OccurredAt.ToUniversalTime();
        var baseline = await repository.GetAsync(keyId, cancel);
        if (baseline is not null)
        {
            transition?.Invoke(baseline, occurredAt);
        }
        else
        {
            // 事件可能早於 KeyCreated 到達：先建立並套用狀態，遲到的 KeyCreated 就不會把它改回觀察期。
            var created = UsageBaseline.Start(keyId, envelope.TenantId, occurredAt);
            transition?.Invoke(created, occurredAt);
            if (transition is null || created.Status != BaselineStatus.Observing)
                repository.Add(created);
        }

        repository.MarkEventProcessed(envelope.EventId, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new TrackKeyLifecycleResponse(Applied: true);
    }
}
