namespace ApiKeyManagement.SharedKernel.Contracts;

public record RateLimitSettings(int QuotaLimit, string QuotaPeriod, int RateLimit, int BurstLimit);

/// <summary>A key's access policy as applied to one validation request.</summary>
public record AccessPolicyDecision(bool SourceIpAllowed, RateLimitSettings RateLimit);
