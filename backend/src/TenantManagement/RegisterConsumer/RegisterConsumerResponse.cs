namespace ApiKeyManagement.TenantManagement.RegisterConsumer;

// api-spec.md §3.1.5.
public record RegisterConsumerResponse(
    string ConsumerId, string TenantId, string Name, string Description, DateTimeOffset CreatedAt);
