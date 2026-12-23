using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

public enum BaselineStatus { Observing, Active, Paused, Archived }

/// <summary>A stretch whose traffic does not count; <paramref name="Until"/> is null while it lasts.</summary>
public sealed record PausedPeriod(DateTimeOffset From, DateTimeOffset? Until);

/// <summary>Periodically computed request-rate statistics of one key, in requests per second.</summary>
public class UsageBaseline : Entity<Guid>
{
    /// <summary>A key is observed this long before its first baseline.</summary>
    public static readonly TimeSpan ObservationPeriod = TimeSpan.FromDays(7);

    public string TenantId { get; private set; } = string.Empty;

    public BaselineStatus Status { get; private set; }

    public DateTimeOffset ObservationStartedAt { get; private set; }

    public BaselineStatus? StatusBeforePause { get; private set; }

    public IReadOnlyList<PausedPeriod> PausedPeriods { get; private set; } = [];

    public double? AvgRequestRate { get; private set; }

    public double? P95RequestRate { get; private set; }

    public DateTimeOffset? LastCalculatedAt { get; private set; }

    /// <summary>Envelope version of the newest state transition applied; null if none is known.</summary>
    public long? LastAppliedVersion { get; private set; }

    /// <summary>False while traffic does not count, and once the key is gone.</summary>
    public bool IsCalculable => Status is BaselineStatus.Observing or BaselineStatus.Active;

    private UsageBaseline() { }

    private UsageBaseline(Guid keyId, string tenantId, DateTimeOffset now) : base(keyId)
    {
        TenantId = tenantId;
        Status = BaselineStatus.Observing;
        ObservationStartedAt = now;
    }

    public static UsageBaseline Start(Guid keyId, string tenantId, DateTimeOffset now)
        => new(keyId, tenantId, now);

    /// <summary>Final: the key is gone, so the statistics are kept but never updated again.</summary>
    public void Archive() => Status = BaselineStatus.Archived;

    /// <returns>False for a transition that a newer one has already overtaken.</returns>
    public bool TryAdvanceTo(long version)
    {
        if (version <= LastAppliedVersion)
            return false;

        LastAppliedVersion = version;
        return true;
    }

    public void Pause(DateTimeOffset at)
    {
        if (!IsCalculable)
            return;

        StatusBeforePause = Status;
        Status = BaselineStatus.Paused;
        PausedPeriods = [.. PausedPeriods, new PausedPeriod(at, null)];
    }

    public void Resume(DateTimeOffset at)
    {
        if (Status != BaselineStatus.Paused)
            return;

        Status = StatusBeforePause ?? BaselineStatus.Observing;
        StatusBeforePause = null;
        PausedPeriods = [.. PausedPeriods.Select(p => p.Until is null ? p with { Until = at } : p)];
    }

    /// <summary>Forgets pauses that no longer overlap anything still measured.</summary>
    public void ForgetPausesBefore(DateTimeOffset since)
        => PausedPeriods = [.. PausedPeriods.Where(p => p.Until is null || p.Until > since)];

    public bool WasPausedDuring(DateTimeOffset minute)
        => PausedPeriods.Any(p => p.From < minute.AddMinutes(1) && (p.Until is null || p.Until > minute));

    public void Recalculate(double avgRequestRate, double p95RequestRate, DateTimeOffset now)
    {
        AvgRequestRate = avgRequestRate;
        P95RequestRate = p95RequestRate;
        LastCalculatedAt = now;
        Status = BaselineStatus.Active;
    }

    /// <returns>Null while there is nothing usable to compare against.</returns>
    public double? RateOf(BaselineMetric metric)
    {
        var rate = metric == BaselineMetric.P95 ? P95RequestRate : AvgRequestRate;
        // 基線為 0 會讓任何流量都超標。
        return rate > 0 ? rate : null;
    }
}
