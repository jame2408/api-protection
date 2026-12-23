namespace ApiKeyManagement.TenantManagement.ListTenants;

public record ListTenantsQuery(int? PageSize, string? Cursor);
