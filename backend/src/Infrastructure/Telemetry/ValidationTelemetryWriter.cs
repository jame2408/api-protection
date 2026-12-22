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
    AppDbContext db,
    ILogger<ValidationTelemetryWriter> logger)
{
    private const int BatchSize = 1000;

    public async Task FlushAsync(CancellationToken cancel = default)
    {
        var batch = new List<ValidationAttempt>(BatchSize);
        while (true)
        {
            while (batch.Count < BatchSize && channel.Reader.TryRead(out var attempt))
                batch.Add(attempt);
            if (batch.Count == 0)
                return;

            // 各寫入目的地各自失敗，互不牽連。
            await TryWriteAsync(() => store.AppendAsync(batch, cancel), cancel);
            await TryWriteAsync(() => CountPerMinuteAsync(batch, cancel), cancel);
            await TryWriteAsync(() => TouchLastUsedAsync(batch, cancel), cancel);
            batch.Clear();
        }
    }

    private async Task TryWriteAsync(Func<Task> write, CancellationToken cancel)
    {
        try
        {
            await write();
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            LogDropped(logger, ex);
        }
    }

    private async Task CountPerMinuteAsync(List<ValidationAttempt> batch, CancellationToken cancel)
    {
        var buckets = batch
            .GroupBy(a => (a.KeyId, Minute: UsageMinuteBucket.MinuteOf(a.Timestamp)))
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

    [LoggerMessage(LogLevel.Warning, "Dropped a batch of validation telemetry")]
    private static partial void LogDropped(ILogger logger, Exception exception);
}
