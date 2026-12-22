namespace ApiKeyManagement.AccessPolicy.UpdateRateLimit;

public record UpdateRateLimitCommand(
    string TenantId,
    Guid KeyId,
    int QuotaLimit,
    string QuotaPeriod,
    int RateLimit,
    int BurstLimit,
    string? ActorConsumerId);
