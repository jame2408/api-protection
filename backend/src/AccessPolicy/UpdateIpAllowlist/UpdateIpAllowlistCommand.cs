namespace ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;

public record UpdateIpAllowlistCommand(
    string TenantId,
    Guid KeyId,
    IReadOnlyList<string> IpAllowlist,
    string? ActorConsumerId);
