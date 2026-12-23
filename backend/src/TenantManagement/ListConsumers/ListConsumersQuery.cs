namespace ApiKeyManagement.TenantManagement.ListConsumers;

public record ListConsumersQuery(string TenantId, int? PageSize, string? Cursor);
