using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.ReactivateTenant;

// api-spec.md §3.1.4 Response.
public record ReactivateTenantResponse(string TenantId, string Name, TenantStatus Status);
