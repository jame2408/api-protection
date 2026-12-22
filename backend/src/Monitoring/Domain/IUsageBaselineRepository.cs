namespace ApiKeyManagement.Monitoring.Domain;

public interface IUsageBaselineRepository
{
    Task<UsageBaseline?> GetAsync(Guid keyId, CancellationToken cancel = default);

    void Add(UsageBaseline baseline);

    Task<bool> IsEventProcessedAsync(Guid eventId, CancellationToken cancel = default);

    /// <summary>Recorded by the same <see cref="SaveChangesAsync"/> as the change it caused.</summary>
    void MarkEventProcessed(Guid eventId, DateTimeOffset at);

    Task SaveChangesAsync(CancellationToken cancel = default);
}
