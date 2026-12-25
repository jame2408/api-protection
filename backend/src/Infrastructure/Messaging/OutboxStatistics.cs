using System.Diagnostics.Metrics;
using ApiKeyManagement.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ApiKeyManagement.Infrastructure.Messaging;

/// <summary>
/// Gauges of the events that have not reached the broker. Every domain event ends up in the audit log,
/// so one stuck or given up is a missing audit entry until someone acts. The figures are database-wide:
/// each instance reports the same ones.
/// </summary>
public sealed class OutboxStatistics
{
    public const string MeterName = "ApiKeyManagement.Outbox";

    /// <summary>Reads only undelivered rows, through IX_OutboxMessages_Unsent.</summary>
    public const string Query =
        """
        SELECT min("CreatedAt") FILTER (WHERE "LastError" IS NULL OR NOT starts_with("LastError", {0})) AS "OldestOwed",
               count(*) FILTER (WHERE starts_with("LastError", {0})) AS "Abandoned"
        FROM "OutboxMessages"
        WHERE "ProcessedAt" IS NULL
        """;

    private static readonly TimeSpan RefreshPeriod = TimeSpan.FromSeconds(30);

    private sealed record Figures(DateTimeOffset? OldestOwed, long Abandoned);

    private readonly TimeProvider _clock;
    private Figures _figures = new(null, 0);
    private DateTimeOffset _nextRefresh;

    public OutboxStatistics(TimeProvider clock, IMeterFactory meterFactory)
    {
        _clock = clock;
        var meter = meterFactory.Create(MeterName);
        // 匯出時用目前時間算年齡：資料庫讀不到時數字仍會繼續變大。
        meter.CreateObservableGauge(
            "apikeymgmt.outbox.oldest_unsent_age",
            () => Volatile.Read(ref _figures).OldestOwed is { } oldest
                ? Math.Max(0, (_clock.GetUtcNow() - oldest).TotalSeconds)
                : 0,
            unit: "s");
        meter.CreateObservableGauge("apikeymgmt.outbox.abandoned", () => Volatile.Read(ref _figures).Abandoned);
    }

    public Task RefreshIfDueAsync(AppDbContext db, CancellationToken cancel = default)
    {
        var now = _clock.GetUtcNow();
        if (now < _nextRefresh)
            return Task.CompletedTask;

        _nextRefresh = now + RefreshPeriod;
        return RefreshAsync(db, cancel);
    }

    public async Task RefreshAsync(AppDbContext db, CancellationToken cancel = default)
    {
        var figures = await db.Database
            .SqlQueryRaw<Figures>(Query, OutboxRelay.AbandonedPrefix)
            .SingleAsync(cancel);
        Volatile.Write(ref _figures, figures);
    }
}
