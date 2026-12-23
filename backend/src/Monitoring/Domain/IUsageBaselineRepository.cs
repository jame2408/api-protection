namespace ApiKeyManagement.Monitoring.Domain;

public interface IUsageBaselineRepository
{
    Task<UsageBaseline?> GetAsync(Guid keyId, CancellationToken cancel = default);

    /// <summary>Read-only; keys without a baseline are left out.</summary>
    Task<IReadOnlyList<UsageBaseline>> ListAsync(
        IReadOnlyCollection<Guid> keyIds, CancellationToken cancel = default);

    void Add(UsageBaseline baseline);

    /// <summary>
    /// Runs <paramref name="action"/> in one transaction that no other change to the same key's baseline
    /// overlaps, whether or not the baseline exists yet. Read the baseline inside the action.
    /// </summary>
    Task<T> InKeyScopeAsync<T>(Guid keyId, Func<Task<T>> action, CancellationToken cancel = default);

    /// <summary>
    /// The next keys after the given one, by id, with an observing or active baseline whose observation
    /// started by <paramref name="startedBy"/>.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListCalculableAsync(
        DateTimeOffset startedBy, Guid after, int take, CancellationToken cancel = default);

    /// <summary>Per-minute request counts of one key within [since, until).</summary>
    IAsyncEnumerable<UsageMinuteBucket> ReadMinuteBucketsAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until);

    Task DeleteMinuteBucketsBeforeAsync(DateTimeOffset before, CancellationToken cancel = default);

    Task<bool> IsEventProcessedAsync(Guid eventId, CancellationToken cancel = default);

    /// <summary>Recorded by the same <see cref="SaveChangesAsync"/> as the change it caused.</summary>
    void MarkEventProcessed(Guid eventId, DateTimeOffset at);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
