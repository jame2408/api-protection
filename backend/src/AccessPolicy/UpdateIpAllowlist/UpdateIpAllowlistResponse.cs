namespace ApiKeyManagement.AccessPolicy.UpdateIpAllowlist;

// api-spec.md §3.3.2.
public record UpdateIpAllowlistResponse(Guid PolicyId, Guid KeyId, IReadOnlyList<string> IpAllowlist);
