using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.AccessPolicy.Application;

public static class AccessPolicyDecisions
{
    /// <summary>The policy as applied to one validation request.</summary>
    public static AccessPolicyDecision For(Domain.AccessPolicy policy, string? sourceIp)
    {
        var limit = policy.RateLimitConfig;

        return new AccessPolicyDecision(
            policy.AllowsSourceIp(sourceIp),
            new RateLimitSettings(limit.QuotaLimit, limit.QuotaPeriod, limit.RateLimit, limit.BurstLimit));
    }
}
