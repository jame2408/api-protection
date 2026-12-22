using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.SuspendTenant;

// api-spec.md §3.1.3 Response.
public record SuspendTenantResponse(string TenantId, string Name, TenantStatus Status);
