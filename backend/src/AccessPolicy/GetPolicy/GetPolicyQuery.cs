namespace ApiKeyManagement.AccessPolicy.GetPolicy;

/// <param name="ActorConsumerId">Set for Consumer actors, who may only read their own keys.</param>
public record GetPolicyQuery(string TenantId, Guid KeyId, string? ActorConsumerId);
