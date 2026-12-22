using ApiKeyManagement.SharedKernel.Domain;

namespace ApiKeyManagement.Monitoring.Domain;

/// <summary>Periodically computed request-rate statistics of one key, in requests per second.</summary>
public class UsageBaseline : Entity<Guid>
{
    public string TenantId { get; private set; } = string.Empty;

    public double? AvgRequestRate { get; private set; }

    public double? P95RequestRate { get; private set; }

    public DateTimeOffset? LastCalculatedAt { get; private set; }

    private UsageBaseline() { }

    private UsageBaseline(Guid keyId, string tenantId) : base(keyId) => TenantId = tenantId;

    public static UsageBaseline Start(Guid keyId, string tenantId) => new(keyId, tenantId);

    public void Recalculate(double avgRequestRate, double p95RequestRate, DateTimeOffset now)
    {
        AvgRequestRate = avgRequestRate;
        P95RequestRate = p95RequestRate;
        LastCalculatedAt = now;
    }

    /// <returns>Null while there is nothing usable to compare against.</returns>
    public double? RateOf(BaselineMetric metric)
    {
        var rate = metric == BaselineMetric.P95 ? P95RequestRate : AvgRequestRate;
        // 基線為 0 會讓任何流量都超標。
        return rate > 0 ? rate : null;
    }
}
