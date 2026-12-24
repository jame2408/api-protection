namespace ApiKeyManagement.SharedKernel.Contracts;

public record RateLimitSettings(int QuotaLimit, string QuotaPeriod, int RateLimit, int BurstLimit);

/// <summary>A key's access policy, applied only when the validation gets that far.</summary>
public interface IAccessPolicyRules
{
    RateLimitSettings RateLimit { get; }

    bool AllowsSourceIp(string? sourceIp);
}
