namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>What keeping audit entries for less time would delete.</summary>
public interface IAuditRetentionImpact
{
    /// <returns>Entries that occurred before the cutoff, counted no further than the limit.</returns>
    Task<int> CountOlderThanAsync(DateTimeOffset cutoff, int limit, CancellationToken cancel = default);
}
