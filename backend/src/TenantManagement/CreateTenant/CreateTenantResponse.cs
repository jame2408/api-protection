using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.CreateTenant;

// api-spec.md §3.1.1 Response.
public record CreateTenantResponse(string TenantId, string Name, TenantStatus Status, DateTimeOffset CreatedAt);
