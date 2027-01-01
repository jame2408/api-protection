using ApiKeyManagement.AccessPolicy.Domain;

namespace ApiKeyManagement.AccessPolicy.UpdateRateLimit;

// api-spec.md §3.3.3.
public record UpdateRateLimitResponse(Guid PolicyId, Guid KeyId, RateLimitConfig RateLimitConfig);
