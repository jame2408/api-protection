namespace ApiKeyManagement.TenantManagement.SuspendTenant;

public record SuspendTenantCommand(string TenantId, string Reason);
