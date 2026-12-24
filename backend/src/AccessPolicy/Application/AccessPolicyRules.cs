using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.AccessPolicy.Application;

public sealed class AccessPolicyRules(Domain.AccessPolicy policy) : IAccessPolicyRules
{
    public RateLimitSettings RateLimit
    {
        get
        {
            var limit = policy.RateLimitConfig;

            return new(limit.QuotaLimit, limit.QuotaPeriod, limit.RateLimit, limit.BurstLimit);
        }
    }

    public bool AllowsSourceIp(string? sourceIp) => policy.AllowsSourceIp(sourceIp);
}
