namespace ApiKeyManagement.AccessPolicy.Domain;

/// <summary>
/// ISO 8601 wire values allowed for <see cref="RateLimitConfig.QuotaPeriod"/>. Kept as named
/// strings rather than TimeSpan because a month has no fixed length.
/// </summary>
public static class QuotaPeriods
{
    public const string PerMinute = "PT1M";
    public const string PerHour = "PT1H";
    public const string PerDay = "P1D";
    public const string PerMonth = "P1M";
}

public record RateLimitConfig(int QuotaLimit, string QuotaPeriod, int RateLimit, int BurstLimit)
{
    // api-spec.md §3.3.1 系統預設值。回傳新實例：EF 不允許多個 entity 共用同一 complex value。
    public static RateLimitConfig SystemDefault() => new(10000, QuotaPeriods.PerHour, 100, 150);
}
