using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Shared Tenant seeding for Given steps; callers own SaveChangesAsync.</summary>
public static class TenantSeeding
{
    /// <summary>Seeds a tenant whose name defaults to its id.</summary>
    public static Tenant AddSeedTenant(
        this FunctionalTestContext ctx, string tenantId, TenantStatus status = TenantStatus.Active)
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = Tenant.Create(tenantId, tenantId, DateTimeOffset.UtcNow);
        db.Tenants.Add(tenant);

        if (status != TenantStatus.Active)
        {
            db.Entry(tenant).Property(t => t.Status).CurrentValue = status;
        }

        return tenant;
    }
}
