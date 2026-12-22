namespace ApiKeyManagement.TenantManagement.RegisterConsumer;

// api-spec.md §3.1.5 Response.
public record RegisterConsumerResponse(
    string ConsumerId, string TenantId, string Name, string Description, DateTimeOffset CreatedAt);
