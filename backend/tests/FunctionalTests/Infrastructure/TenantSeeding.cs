using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Shared Tenant / Consumer seeding for Given steps; callers own SaveChangesAsync.</summary>
public static class TenantSeeding
{
    /// <summary>Seeds a tenant whose name defaults to its id.</summary>
    public static Tenant AddSeedTenant(
        this FunctionalTestContext ctx, string tenantId, TenantStatus status = TenantStatus.Active)
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = Tenant.Create(tenantId, tenantId, DateTimeOffset.UtcNow);
        if (status == TenantStatus.Suspended)
        {
            tenant.Suspend("seed", DateTimeOffset.UtcNow);
        }

        db.Tenants.Add(tenant);

        return tenant;
    }

    /// <summary>Seeds a consumer whose name defaults to its id.</summary>
    public static Consumer AddSeedConsumer(this FunctionalTestContext ctx, string consumerId, string tenantId)
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var consumer = Consumer.Create(consumerId, tenantId, consumerId, null, DateTimeOffset.UtcNow);
        db.Consumers.Add(consumer);

        return consumer;
    }
}
