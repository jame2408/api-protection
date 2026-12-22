namespace ApiKeyManagement.TenantManagement.UpdateConsumer;

// api-spec.md §3.1.8 Response.
public record UpdateConsumerResponse(
    string ConsumerId, string TenantId, string Name, string Description, DateTimeOffset CreatedAt);
