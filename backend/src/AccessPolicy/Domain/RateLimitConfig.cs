using System.ComponentModel.DataAnnotations;
using ApiKeyManagement.SharedKernel.Domain;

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

    public static readonly IReadOnlyList<string> All = [PerMinute, PerHour, PerDay, PerMonth];
}

public record RateLimitConfig(
    int QuotaLimit,
    [property: AllowedValues("PT1M", "PT1H", "P1D", "P1M")] string QuotaPeriod,
    int RateLimit,
    int BurstLimit)
{
    /// <summary>Validating factory for caller-supplied values (INV-4).</summary>
    public static Result<RateLimitConfig, Failure> Create(
        int quotaLimit, string quotaPeriod, int rateLimit, int burstLimit)
    {
        if (quotaLimit <= 0)
            return FailureProvider.CreateFailure(PolicyFailureCodes.ValidationErrorQuotaLimit);

        if (rateLimit <= 0)
            return FailureProvider.CreateFailure(PolicyFailureCodes.ValidationErrorRateLimit);

        if (burstLimit < rateLimit)
            return FailureProvider.CreateFailure(PolicyFailureCodes.BurstLimitInvalid);

        if (quotaPeriod is null || !QuotaPeriods.All.Contains(quotaPeriod))
            return FailureProvider.CreateFailure(PolicyFailureCodes.ValidationErrorQuotaPeriod);

        return new RateLimitConfig(quotaLimit, quotaPeriod, rateLimit, burstLimit);
    }

    // api-spec.md §3.3.1 系統預設值。回傳新實例：EF 不允許多個 entity 共用同一 complex value。
    public static RateLimitConfig SystemDefault() => new(10000, QuotaPeriods.PerHour, 100, 150);
}
