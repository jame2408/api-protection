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

    private static readonly HashSet<string> Reversible = new(["KeyLocked", "KeyUnlocked"], StringComparer.Ordinal);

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
        if (envelope.EventType != KeyCreated && !Transitions.ContainsKey(envelope.EventType))
            return new TrackKeyLifecycleResponse(Applied: false);
        if (string.IsNullOrWhiteSpace(envelope.TenantId))
            return FailureProvider.CreateFailure(TrackKeyLifecycleFailureCodes.TenantIdMissing);

        var keyId = Guid.Parse(envelope.AggregateId);
        // 同一金鑰的事件會被並行消費：讀取與寫入必須在同一個鎖內，否則兩邊都建立或互相覆蓋。
        var applied = await repository.InKeyScopeAsync(
            keyId, () => TrackAsync(keyId, envelope.TenantId, envelope, cancel), cancel);

        return new TrackKeyLifecycleResponse(applied);
    }

    private async Task<bool> TrackAsync(
        Guid keyId, string tenantId, DomainEventEnvelope envelope, CancellationToken cancel)
    {
        // 投遞至少一次：以 eventId 去重。
        if (await repository.IsEventProcessedAsync(envelope.EventId, cancel))
            return false;

        var occurredAt = envelope.OccurredAt.ToUniversalTime();
        var baseline = await repository.GetAsync(keyId, cancel);
        if (baseline is not null)
        {
            Apply(baseline, envelope, occurredAt);
        }
        else
        {
            // 事件可能早於 KeyCreated 到達：先建立並套用狀態，遲到的 KeyCreated 就不會把它改回觀察期。
            // 解鎖也要落庫，否則版本沒記下，更舊的鎖定隨後抵達會停在 Paused。
            var created = UsageBaseline.Start(keyId, tenantId, occurredAt);
            Apply(created, envelope, occurredAt);
            repository.Add(created);
        }

        repository.MarkEventProcessed(envelope.EventId, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return true;
    }

    // 事件不保證依序送達。只有鎖定與解鎖會互相推翻；其餘是終態，晚到也照套用。
    private static void Apply(UsageBaseline baseline, DomainEventEnvelope envelope, DateTimeOffset at)
    {
        if (!Transitions.TryGetValue(envelope.EventType, out var transition))
            return;

        var isNewer = baseline.TryAdvanceTo(envelope.Version);
        if (isNewer || !Reversible.Contains(envelope.EventType))
            transition(baseline, at);
    }
}
