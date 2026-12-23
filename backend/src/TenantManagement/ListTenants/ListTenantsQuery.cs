using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.ListTenants;

public record ListTenantsQuery(TenantListFilter Filter, int? PageSize, string? Cursor);
