namespace ApiKeyManagement.KeyLifecycle.GetKey;

/// <param name="ActorConsumerId">Set for Consumer actors, who may only read their own keys.</param>
public record GetKeyQuery(string TenantId, Guid KeyId, string? ActorConsumerId);
