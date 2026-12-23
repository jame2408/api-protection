using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>One key whose last ten attempts all failed.</summary>
internal sealed class FailingAttempts(string tenantId, Guid keyId, DateTimeOffset now) : IUsageMetricsStore
{
    private const int Count = 10;

    public Task<IReadOnlyList<Guid>> GetActiveKeyIdsAsync(DateTimeOffset since, CancellationToken cancel = default)
        => Task.FromResult<IReadOnlyList<Guid>>([keyId]);

    public Task<IReadOnlyList<AttemptCounts>> CountAsync(
        IReadOnlyCollection<Guid> keyIds, DateTimeOffset since, DateTimeOffset until,
        CancellationToken cancel = default)
        => Task.FromResult<IReadOnlyList<AttemptCounts>>([new AttemptCounts(keyId, Count, Count)]);

    public Task<string?> FindTenantIdAsync(Guid id, CancellationToken cancel = default)
        => Task.FromResult<string?>(tenantId);

    public Task<IReadOnlyList<UsageSample>> GetSamplesAsync(
        Guid id, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default)
        => Task.FromResult<IReadOnlyList<UsageSample>>(
            [.. Enumerable.Repeat(new UsageSample(tenantId, "10.0.0.1", now, false), Count)]);
}
