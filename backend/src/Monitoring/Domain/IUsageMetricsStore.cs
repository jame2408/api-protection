namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>One recorded validation of a key.</summary>
public sealed record UsageSample(string TenantId, string SourceIp, DateTimeOffset Timestamp, bool Success);

/// <summary>Sliding-window view of the validation telemetry.</summary>
public interface IUsageMetricsStore
{
    Task<IReadOnlyList<Guid>> GetActiveKeyIdsAsync(DateTimeOffset since, CancellationToken cancel = default);

    /// <summary>Attempts of one key within [since, until], oldest first.</summary>
    Task<IReadOnlyList<UsageSample>> GetSamplesAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default);
}
