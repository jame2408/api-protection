namespace ApiKeyManagement.TenantManagement.RegisterConsumer;

public record RegisterConsumerCommand(string TenantId, string Name, string? Description);
