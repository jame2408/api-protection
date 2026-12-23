using System.Runtime.CompilerServices;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ApiKeyManagement.Infrastructure.Telemetry;

/// <summary>
/// ADR-001: one sorted set per key scored by time in milliseconds, a second one holding only its
/// failures so that both can be counted without being read, plus an index of keys by their latest
/// attempt.
/// </summary>
public sealed class RedisUsageMetricsStore(
    IConnectionMultiplexer redis,
    IOptions<TelemetryOptions> options,
    TimeProvider clock) : IUsageMetricsStore
{
    private const string ActiveKeys = "mon:active-keys";
    private const int MaxSourceIpLength = 64;
    private const int PageSize = 500;

    /// <param name="keepFor">Shortens the configured retention.</param>
    public async Task AppendAsync(
        IReadOnlyList<ValidationAttempt> attempts, TimeSpan? keepFor = null, CancellationToken cancel = default)
    {
        var retention = keepFor < options.Value.Retention ? keepFor.Value : options.Value.Retention;
        var expired = Score(clock.GetUtcNow() - retention);
        var batch = redis.GetDatabase().CreateBatch();
        var writes = new List<Task>();

        foreach (var group in attempts.GroupBy(a => a.KeyId))
        {
            Append(AttemptsKey(group.Key), group);
            if (group.Any(a => !a.Success))
                Append(FailuresKey(group.Key), group.Where(a => !a.Success));
            writes.Add(batch.SortedSetAddAsync(
                ActiveKeys, group.Key.ToString("N"), Score(group.Max(a => a.Timestamp)), SortedSetWhen.GreaterThan));
        }

        writes.Add(batch.SortedSetRemoveRangeByScoreAsync(ActiveKeys, double.NegativeInfinity, expired));
        batch.Execute();
        await Task.WhenAll(writes).WaitAsync(cancel);

        void Append(RedisKey key, IEnumerable<ValidationAttempt> added)
        {
            writes.Add(batch.SortedSetAddAsync(
                key, added.Select(a => new SortedSetEntry(Encode(a), Score(a.Timestamp))).ToArray()));
            writes.Add(batch.SortedSetRemoveRangeByScoreAsync(key, double.NegativeInfinity, expired));
            writes.Add(batch.SortedSetRemoveRangeByRankAsync(key, 0, -(options.Value.MaxAttemptsPerKey + 1)));
            writes.Add(batch.KeyExpireAsync(key, retention));
        }
    }

    public async Task<IReadOnlyList<AttemptCounts>> CountAsync(
        IReadOnlyCollection<Guid> keyIds, DateTimeOffset since, DateTimeOffset until,
        CancellationToken cancel = default)
    {
        var batch = redis.GetDatabase().CreateBatch();
        var reads = keyIds
            .Select(keyId => (
                KeyId: keyId,
                Total: batch.SortedSetLengthAsync(AttemptsKey(keyId), Score(since), Score(until)),
                Failures: batch.SortedSetLengthAsync(FailuresKey(keyId), Score(since), Score(until))))
            .ToList();
        batch.Execute();
        await Task.WhenAll(reads.SelectMany(read => new[] { read.Total, read.Failures })).WaitAsync(cancel);

        var counts = new List<AttemptCounts>(reads.Count);
        foreach (var (keyId, total, failures) in reads)
            counts.Add(Clamped(keyId, await total, await failures));

        return counts;
    }

    public async Task<string?> FindTenantIdAsync(Guid keyId, CancellationToken cancel = default)
    {
        var latest = await redis.GetDatabase()
            .SortedSetRangeByRankWithScoresAsync(AttemptsKey(keyId), -1, -1)
            .WaitAsync(cancel);

        return latest.Length == 0 ? null : Decode(latest[0]).TenantId;
    }

    public async IAsyncEnumerable<Guid> ReadActiveKeyIdsAsync(
        DateTimeOffset since, [EnumeratorCancellation] CancellationToken cancel = default)
    {
        // 金鑰一被使用就換位置，以名次分頁會漏掉；SCAN 保證全程都在的成員至少出現一次。
        var from = Score(since);
        await foreach (var entry in redis.GetDatabase()
            .SortedSetScanAsync(ActiveKeys, pageSize: PageSize).WithCancellation(cancel))
        {
            if (entry.Score >= from)
                yield return Guid.ParseExact(entry.Element.ToString(), "N");
        }
    }

    public async IAsyncEnumerable<UsageSample> ReadSamplesAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until,
        [EnumeratorCancellation] CancellationToken cancel = default)
    {
        SortedSetEntry[] page;
        for (var skip = 0L; ; skip += page.Length)
        {
            page = await redis.GetDatabase()
                .SortedSetRangeByScoreWithScoresAsync(
                    AttemptsKey(keyId), Score(since), Score(until), skip: skip, take: PageSize)
                .WaitAsync(cancel);
            foreach (var entry in page)
                yield return Decode(entry);

            if (page.Length < PageSize)
                yield break;
        }
    }

    // 兩個集合先後讀取，其間寫入的失敗可能只算進後者。
    private static AttemptCounts Clamped(Guid keyId, long total, long failures)
        => new(keyId, total, Math.Min(failures, total));

    private static RedisKey AttemptsKey(Guid keyId) => $"mon:attempts:{keyId:N}";

    private static RedisKey FailuresKey(Guid keyId) => $"mon:failures:{keyId:N}";

    private static double Score(DateTimeOffset time) => time.ToUnixTimeMilliseconds();

    // 前綴的隨機 id 讓同一毫秒的相同嘗試不會在集合裡互相覆蓋。
    private static RedisValue Encode(ValidationAttempt attempt)
    {
        // 來源 IP 由呼叫端提供：去掉分隔字元並限長。
        // 缺漏時視為空字串，一筆壞資料不得讓整批寫入失敗。
        var ip = (attempt.SourceIp ?? string.Empty).Replace("|", string.Empty, StringComparison.Ordinal);
        ip = ip[..Math.Min(ip.Length, MaxSourceIpLength)];

        return $"{Guid.NewGuid():N}|{(attempt.Success ? 1 : 0)}|{ip}|{attempt.TenantId}";
    }

    private static UsageSample Decode(SortedSetEntry entry)
    {
        var parts = entry.Element.ToString().Split('|', 4);

        return new UsageSample(
            TenantId: parts[3],
            SourceIp: parts[2],
            Timestamp: DateTimeOffset.FromUnixTimeMilliseconds((long)entry.Score),
            Success: parts[1] == "1");
    }
}
