namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>One recorded validation of a key.</summary>
public sealed record UsageSample(string TenantId, string SourceIp, DateTimeOffset Timestamp, bool Success);

/// <summary>How often one key was validated within a window.</summary>
public sealed record AttemptCounts(Guid KeyId, long Total, long Failures);

/// <summary>Sliding-window view of the validation telemetry.</summary>
public interface IUsageMetricsStore
{
    /// <summary>
    /// Keys with an attempt since then, read in small pages. One may come up twice when it is used meanwhile.
    /// </summary>
    IAsyncEnumerable<Guid> ReadActiveKeyIdsAsync(DateTimeOffset since, CancellationToken cancel = default);

    /// <summary>Counts within [since, until] without reading the attempts themselves.</summary>
    Task<IReadOnlyList<AttemptCounts>> CountAsync(
        IReadOnlyCollection<Guid> keyIds, DateTimeOffset since, DateTimeOffset until,
        CancellationToken cancel = default);

    /// <summary>Tenant of the key's latest attempt; null once its attempts have expired.</summary>
    Task<string?> FindTenantIdAsync(Guid keyId, CancellationToken cancel = default);

    /// <summary>
    /// Attempts of one key within [since, until], oldest first, read in small pages. Costs in proportion to
    /// the key's traffic; an attempt recorded late may shift a page and repeat its neighbour.
    /// </summary>
    IAsyncEnumerable<UsageSample> ReadSamplesAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default);
}
