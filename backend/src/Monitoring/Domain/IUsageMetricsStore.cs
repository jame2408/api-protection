namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>One recorded validation of a key.</summary>
public sealed record UsageSample(string TenantId, string SourceIp, DateTimeOffset Timestamp, bool Success);

/// <summary>How often one key was validated within a window.</summary>
public sealed record AttemptCounts(Guid KeyId, long Total, long Failures);

/// <summary>Sliding-window view of the validation telemetry.</summary>
public interface IUsageMetricsStore
{
    Task<IReadOnlyList<Guid>> GetActiveKeyIdsAsync(DateTimeOffset since, CancellationToken cancel = default);

    /// <summary>Counts within [since, until] without reading the attempts themselves.</summary>
    Task<IReadOnlyList<AttemptCounts>> CountAsync(
        IReadOnlyCollection<Guid> keyIds, DateTimeOffset since, DateTimeOffset until,
        CancellationToken cancel = default);

    /// <summary>Tenant of the key's latest attempt; null once its attempts have expired.</summary>
    Task<string?> FindTenantIdAsync(Guid keyId, CancellationToken cancel = default);

    /// <summary>
    /// Attempts of one key within [since, until], oldest first. Costs in proportion to the key's traffic.
    /// </summary>
    Task<IReadOnlyList<UsageSample>> GetSamplesAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default);
}
