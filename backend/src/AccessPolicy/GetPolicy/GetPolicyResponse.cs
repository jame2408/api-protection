using ApiKeyManagement.AccessPolicy.Domain;

namespace ApiKeyManagement.AccessPolicy.GetPolicy;

/// <summary>api-spec.md §3.3.1.</summary>
public record GetPolicyResponse(
    Guid PolicyId, Guid KeyId, string TenantId, IReadOnlyList<string> IpAllowlist, RateLimitConfig RateLimitConfig);
