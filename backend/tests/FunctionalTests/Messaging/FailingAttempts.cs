using ApiKeyManagement.Monitoring.Domain;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>One key whose last ten attempts all failed.</summary>
internal sealed class FailingAttempts(string tenantId, Guid keyId, DateTimeOffset now) : IUsageMetricsStore
{
    private const int Count = 10;

    public IAsyncEnumerable<Guid> ReadActiveKeyIdsAsync(DateTimeOffset since, CancellationToken cancel = default)
        => new[] { keyId }.ToAsyncEnumerable();

    public Task<IReadOnlyList<AttemptCounts>> CountAsync(
        IReadOnlyCollection<Guid> keyIds, DateTimeOffset since, DateTimeOffset until,
        CancellationToken cancel = default)
        => Task.FromResult<IReadOnlyList<AttemptCounts>>([new AttemptCounts(keyId, Count, Count)]);

    public Task<string?> FindTenantIdAsync(Guid id, CancellationToken cancel = default)
        => Task.FromResult<string?>(tenantId);

    public IAsyncEnumerable<UsageSample> ReadSamplesAsync(
        Guid id, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default)
        => Enumerable.Repeat(new UsageSample(tenantId, "10.0.0.1", now, false), Count).ToAsyncEnumerable();
}
