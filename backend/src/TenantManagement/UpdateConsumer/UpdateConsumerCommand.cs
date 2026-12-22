namespace ApiKeyManagement.TenantManagement.UpdateConsumer;

public record UpdateConsumerCommand(string TenantId, string ConsumerId, string Name, string? Description);
