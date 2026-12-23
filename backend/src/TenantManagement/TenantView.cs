using ApiKeyManagement.TenantManagement.Domain;

namespace ApiKeyManagement.TenantManagement;

/// <summary>Wire shape of a tenant (api-spec.md §3.1.2 / §3.1.2a).</summary>
public record TenantView(string TenantId, string Name, TenantStatus Status, DateTimeOffset CreatedAt)
{
    public static TenantView From(Tenant tenant)
        => new(tenant.Id, tenant.Name, tenant.Status, tenant.CreatedAt);
}
