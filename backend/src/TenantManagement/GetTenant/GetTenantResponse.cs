using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement.GetTenant;

/// <summary>api-spec.md §3.1.2.</summary>
public record GetTenantResponse(string TenantId, string Name, TenantStatus Status, DateTimeOffset CreatedAt);
