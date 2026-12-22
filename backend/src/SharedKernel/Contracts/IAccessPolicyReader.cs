namespace ApiKeyManagement.SharedKernel.Contracts;

/// <summary>A key's access policy as applied to one validation request.</summary>
public record RateLimitSettings(int QuotaLimit, string QuotaPeriod, int RateLimit, int BurstLimit);

public record AccessPolicyDecision(bool SourceIpAllowed, RateLimitSettings RateLimit);

public interface IAccessPolicyReader
{
    /// <returns>Null when the key has no policy.</returns>
    Task<AccessPolicyDecision?> EvaluateAsync(
        Guid keyId, string tenantId, string? sourceIp, CancellationToken cancel = default);
}
