using System.ComponentModel.DataAnnotations;

namespace ApiKeyManagement.SharedKernel.Contracts;

public record RateLimitSettings(
    int QuotaLimit,
    [property: AllowedValues("PT1M", "PT1H", "P1D", "P1M")] string QuotaPeriod,
    int RateLimit,
    int BurstLimit);

/// <summary>A key's access policy, applied only when the validation gets that far.</summary>
public interface IAccessPolicyRules
{
    RateLimitSettings RateLimit { get; }

    bool AllowsSourceIp(string? sourceIp);
}
