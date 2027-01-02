using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Telemetry;

/// <summary>
/// Drains the buffer: attempts go to Redis and the per-minute counts, successful ones also
/// advance the key's ApiKeyUsage row.
/// A batch that cannot be written is dropped (telemetry tolerates loss).
/// </summary>
public sealed partial class ValidationTelemetryWriter(
    ValidationTelemetryChannel channel,
    RedisUsageMetricsStore store,
    IDetectionRuleRepository rules,
    AppDbContext db,
    TimeProvider clock,
    ILogger<ValidationTelemetryWriter> logger)
{
    private const int BatchSize = 1000;

    // 剛啟用的規則馬上有一段歷史可看；多留的一分鐘讓偵測在寫入之後才跑也讀得到完整窗口。
    private static readonly TimeSpan MinimumRetention = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan WindowMargin = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RetentionRefresh = TimeSpan.FromSeconds(30);

    /// <param name="cancel">Stops taking further batches; the one already taken is still written.</param>
    /// <param name="abandon">Gives up the writes in progress.</param>
    public async Task FlushAsync(CancellationToken cancel = default, CancellationToken abandon = default)
    {
        var batch = new List<ValidationAttempt>(BatchSize);
        TimeSpan? keepFor = null;
        long? readAt = null;
        while (!cancel.IsCancellationRequested)
        {
            while (batch.Count < BatchSize && channel.Reader.TryRead(out var attempt))
                batch.Add(attempt);
            if (batch.Count == 0)
                return;

            // 各寫入目的地各自失敗，互不牽連。
            // 流量大時佇列一直有新資料，這個迴圈可能長時間不結束：依時間重讀，新啟用的規則才會生效。
            if (readAt is null || clock.GetElapsedTime(readAt.Value) >= RetentionRefresh)
            {
                readAt = clock.GetTimestamp();
                keepFor = await FindRetentionAsync(abandon);
            }

            // Redis 與資料庫同時寫：關機時限內，一邊沒有回應不會拖掉另一邊。
            await Task.WhenAll(
                WriteToRedisAsync(batch, keepFor, abandon),
                WriteToDatabaseAsync(batch, abandon));
            batch.Clear();
        }

        if (abandon.IsCancellationRequested && channel.Reader.Count > 0)
            LogAbandoned(logger, channel.Reader.Count);
    }

    private async Task WriteToRedisAsync(
        List<ValidationAttempt> batch, TimeSpan? keepFor, CancellationToken cancel)
    {
        if (!await TryWriteAsync(() => store.AppendAsync(batch, keepFor, cancel)))
            channel.CountNotInRedis(batch.Count);
    }

    // 同一個 DbContext 不可並行使用。
    private async Task WriteToDatabaseAsync(List<ValidationAttempt> batch, CancellationToken cancel)
    {
        var counted = await TryWriteAsync(() => CountPerMinuteAsync(batch, cancel));
        var touched = await TryWriteAsync(() => TouchLastUsedAsync(batch, cancel));
        // 兩個寫入是同一批驗證，只算一次。
        if (!counted || !touched)
            channel.CountNotInDatabase(batch.Count);
    }

    /// <summary>Attempts older than every active rule's window are never read again.</summary>
    /// <returns>Null, meaning the full retention, while the rules cannot be read.</returns>
    private async Task<TimeSpan?> FindRetentionAsync(CancellationToken cancel)
    {
        try
        {
            var active = await rules.GetActiveAsync(cancel);

            return active.Select(rule => rule.Condition.Window + WindowMargin).Append(MinimumRetention).Max();
        }
        catch (Exception ex)
        {
            LogRulesUnavailable(logger, ex);

            return null;
        }
    }

    private async Task<bool> TryWriteAsync(Func<Task> write)
    {
        try
        {
            await write();

            return true;
        }
        catch (Exception ex)
        {
            LogDropped(logger, ex);

            return false;
        }
    }

    private async Task CountPerMinuteAsync(List<ValidationAttempt> batch, CancellationToken cancel)
    {
        var buckets = batch
            .GroupBy(a => (a.KeyId, Minute: UsageMinuteBucket.MinuteOf(a.Timestamp)))
            .OrderBy(bucket => bucket.Key) // 固定寫入順序，避免多實例互鎖。
            .ToList();
        var keyIds = buckets.Select(b => b.Key.KeyId).ToArray();
        var minutes = buckets.Select(b => b.Key.Minute).ToArray();
        var counts = buckets.Select(b => (long)b.Count()).ToArray();

        // 多實例同時累加同一分鐘：交給資料庫做原子 upsert。
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "UsageMinuteBuckets" ("KeyId", "MinuteStart", "Requests")
            SELECT * FROM unnest({keyIds}, {minutes}, {counts})
            ON CONFLICT ("KeyId", "MinuteStart")
            DO UPDATE SET "Requests" = "UsageMinuteBuckets"."Requests" + EXCLUDED."Requests"
            """,
            cancel);
    }

    private async Task TouchLastUsedAsync(List<ValidationAttempt> batch, CancellationToken cancel)
    {
        var latest = batch.Where(a => a.Success)
            .GroupBy(a => a.KeyId)
            .OrderBy(group => group.Key) // 固定寫入順序，避免多實例互鎖。
            .ToList();
        if (latest.Count == 0)
            return;

        var keyIds = latest.Select(g => g.Key).ToArray();
        var usedAt = latest.Select(g => g.Max(a => a.Timestamp).ToUniversalTime()).ToArray();

        // 批次可能亂序到達，只往後推。
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "ApiKeyUsage" ("KeyId", "LastUsedAt")
            SELECT * FROM unnest({keyIds}, {usedAt})
            ON CONFLICT ("KeyId")
            DO UPDATE SET "LastUsedAt" = GREATEST("ApiKeyUsage"."LastUsedAt", EXCLUDED."LastUsedAt")
            """,
            cancel);
    }

    [LoggerMessage(LogLevel.Warning, "Active detection rules unavailable; keeping telemetry for the full retention")]
    private static partial void LogRulesUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Warning, "Dropped a batch of validation telemetry")]
    private static partial void LogDropped(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Warning, "Out of time to stop; {Count} validation attempts were not written")]
    private static partial void LogAbandoned(ILogger logger, int count);
}
