namespace ApiKeyManagement.Monitoring.Domain;

public interface IUsageBaselineRepository
{
    Task<UsageBaseline?> GetAsync(Guid keyId, CancellationToken cancel = default);

    void Add(UsageBaseline baseline);

    /// <summary>Observing or active baselines whose observation started by <paramref name="startedBy"/>.</summary>
    Task<IReadOnlyList<UsageBaseline>> GetCalculableAsync(
        DateTimeOffset startedBy, CancellationToken cancel = default);

    /// <summary>Per-minute request counts of one key within [since, until).</summary>
    Task<IReadOnlyList<UsageMinuteBucket>> GetMinuteBucketsAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default);

    Task DeleteMinuteBucketsBeforeAsync(DateTimeOffset before, CancellationToken cancel = default);

    Task<bool> IsEventProcessedAsync(Guid eventId, CancellationToken cancel = default);

    /// <summary>Recorded by the same <see cref="SaveChangesAsync"/> as the change it caused.</summary>
    void MarkEventProcessed(Guid eventId, DateTimeOffset at);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
