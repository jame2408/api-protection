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

    /// <summary>Two commands of about 120 bytes each per key: the send buffer stays well below the LOH limit.</summary>
    private const int KeysPerCount = 200;

    /// <summary>Up to nine commands per attempt; the same limit on the send buffer.</summary>
    private const int AttemptsPerWrite = 50;

    /// <param name="keepFor">Shortens the configured retention.</param>
    public async Task AppendAsync(
        IReadOnlyList<ValidationAttempt> attempts, TimeSpan? keepFor = null, CancellationToken cancel = default)
    {
        var retention = keepFor < options.Value.Retention ? keepFor.Value : options.Value.Retention;
        var expired = Score(clock.GetUtcNow() - retention);
        var database = redis.GetDatabase();

        foreach (var part in attempts.Chunk(AttemptsPerWrite))
            await AppendAsync(database, part, retention, expired, cancel);

        await database.SortedSetRemoveRangeByScoreAsync(ActiveKeys, double.NegativeInfinity, expired)
            .WaitAsync(cancel);
    }

    private async Task AppendAsync(
        IDatabase database, ValidationAttempt[] attempts, TimeSpan retention, double expired, CancellationToken cancel)
    {
        var batch = database.CreateBatch();
        var writes = new List<Task>();

        foreach (var group in attempts.GroupBy(a => a.KeyId))
        {
            Append(AttemptsKey(group.Key), group);
            if (group.Any(a => !a.Success))
                Append(FailuresKey(group.Key), group.Where(a => !a.Success));
            writes.Add(batch.SortedSetAddAsync(
                ActiveKeys, group.Key.ToString("N"), Score(group.Max(a => a.Timestamp)), SortedSetWhen.GreaterThan));
        }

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
        var counts = new List<AttemptCounts>(keyIds.Count);
        // 分段送：一次送出所有金鑰的指令，傳送緩衝會長到進入 LOH。
        foreach (var keys in keyIds.Chunk(KeysPerCount))
        {
            var batch = redis.GetDatabase().CreateBatch();
            var reads = keys
                .Select(keyId => (
                    KeyId: keyId,
                    Total: batch.SortedSetLengthAsync(AttemptsKey(keyId), Score(since), Score(until)),
                    Failures: batch.SortedSetLengthAsync(FailuresKey(keyId), Score(since), Score(until))))
                .ToList();
            batch.Execute();
            await Task.WhenAll(reads.SelectMany(read => new[] { read.Total, read.Failures })).WaitAsync(cancel);

            foreach (var (keyId, total, failures) in reads)
            {
                var attempts = await total;
                var failed = attempts >= options.Value.MaxAttemptsPerKey
                    ? await CountFailuresSinceOldestAttemptAsync(keyId, since, until, cancel)
                    : await failures;
                // 兩個集合先後讀取，其間寫入的失敗可能只算進後者。
                counts.Add(new AttemptCounts(keyId, attempts, Math.Min(failed, attempts)));
            }
        }

        return counts;
    }

    // 筆數達上限的金鑰只留下窗口的後段；失敗的集合較小、留得更久，不從同一點起算會高估失敗率。
    private async Task<long> CountFailuresSinceOldestAttemptAsync(
        Guid keyId, DateTimeOffset since, DateTimeOffset until, CancellationToken cancel)
    {
        var database = redis.GetDatabase();
        var oldest = await database.SortedSetRangeByRankWithScoresAsync(AttemptsKey(keyId), 0, 0).WaitAsync(cancel);
        var from = oldest.Length == 0 ? Score(since) : Math.Max(Score(since), oldest[0].Score);

        return await database.SortedSetLengthAsync(FailuresKey(keyId), from, Score(until)).WaitAsync(cancel);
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
        // 從上一頁最後的時間接續，只略過同一毫秒已讀過的；以總筆數略過的成本會隨筆數平方成長。
        var from = Score(since);
        var readAtFrom = 0L;
        while (true)
        {
            var page = await redis.GetDatabase()
                .SortedSetRangeByScoreWithScoresAsync(
                    AttemptsKey(keyId), from, Score(until), skip: readAtFrom, take: PageSize)
                .WaitAsync(cancel);
            foreach (var entry in page)
            {
                readAtFrom = entry.Score == from ? readAtFrom + 1 : 1;
                from = entry.Score;
                yield return Decode(entry);
            }

            if (page.Length < PageSize)
                yield break;
        }
    }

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
