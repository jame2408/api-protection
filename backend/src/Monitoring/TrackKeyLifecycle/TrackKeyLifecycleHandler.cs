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
    private static readonly HashSet<string> Relevant = new(StringComparer.Ordinal) { "KeyCreated" };

    public async Task<Result<TrackKeyLifecycleResponse, Failure>> HandleAsync(
        DomainEventEnvelope envelope, CancellationToken cancel = default)
    {
        // 投遞至少一次：以 eventId 去重。
        if (!Relevant.Contains(envelope.EventType)
            || await repository.IsEventProcessedAsync(envelope.EventId, cancel))
        {
            return new TrackKeyLifecycleResponse(Applied: false);
        }

        if (string.IsNullOrWhiteSpace(envelope.TenantId))
            return FailureProvider.CreateFailure(TrackKeyLifecycleFailureCodes.TenantIdMissing);

        var keyId = Guid.Parse(envelope.AggregateId);
        if (await repository.GetAsync(keyId, cancel) is null)
            repository.Add(UsageBaseline.Start(keyId, envelope.TenantId, envelope.OccurredAt.ToUniversalTime()));

        repository.MarkEventProcessed(envelope.EventId, clock.GetUtcNow());
        await repository.SaveChangesAsync(cancel);

        return new TrackKeyLifecycleResponse(Applied: true);
    }
}
