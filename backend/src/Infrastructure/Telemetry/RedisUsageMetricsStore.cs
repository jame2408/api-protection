using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ApiKeyManagement.Infrastructure.Telemetry;

/// <summary>
/// ADR-001: one sorted set per key scored by time in milliseconds, plus an index of keys by
/// their latest attempt.
/// </summary>
public sealed class RedisUsageMetricsStore(
    IConnectionMultiplexer redis,
    IOptions<TelemetryOptions> options,
    TimeProvider clock) : IUsageMetricsStore
{
    private const string ActiveKeys = "mon:active-keys";
    private const int MaxSourceIpLength = 64;

    public async Task AppendAsync(IReadOnlyList<ValidationAttempt> attempts, CancellationToken cancel = default)
    {
        var retention = options.Value.Retention;
        var expired = Score(clock.GetUtcNow() - retention);
        var batch = redis.GetDatabase().CreateBatch();
        var writes = new List<Task>();

        foreach (var group in attempts.GroupBy(a => a.KeyId))
        {
            var key = AttemptsKey(group.Key);
            writes.Add(batch.SortedSetAddAsync(
                key, group.Select(a => new SortedSetEntry(Encode(a), Score(a.Timestamp))).ToArray()));
            writes.Add(batch.SortedSetRemoveRangeByScoreAsync(key, double.NegativeInfinity, expired));
            writes.Add(batch.SortedSetRemoveRangeByRankAsync(key, 0, -(options.Value.MaxAttemptsPerKey + 1)));
            writes.Add(batch.KeyExpireAsync(key, retention));
            writes.Add(batch.SortedSetAddAsync(
                ActiveKeys, group.Key.ToString("N"), Score(group.Max(a => a.Timestamp)), SortedSetWhen.GreaterThan));
        }

        writes.Add(batch.SortedSetRemoveRangeByScoreAsync(ActiveKeys, double.NegativeInfinity, expired));
        batch.Execute();
        await Task.WhenAll(writes).WaitAsync(cancel);
    }

    public async Task<IReadOnlyList<Guid>> GetActiveKeyIdsAsync(
        DateTimeOffset since, CancellationToken cancel = default)
    {
        var members = await redis.GetDatabase()
            .SortedSetRangeByScoreAsync(ActiveKeys, Score(since))
            .WaitAsync(cancel);

        return members.Select(member => Guid.ParseExact(member.ToString(), "N")).ToList();
    }

    public async Task<IReadOnlyList<UsageSample>> GetSamplesAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel = default)
    {
        var entries = await redis.GetDatabase()
            .SortedSetRangeByScoreWithScoresAsync(AttemptsKey(keyId), Score(since), Score(until))
            .WaitAsync(cancel);

        return entries.Select(Decode).ToList();
    }

    private static RedisKey AttemptsKey(Guid keyId) => $"mon:attempts:{keyId:N}";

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
