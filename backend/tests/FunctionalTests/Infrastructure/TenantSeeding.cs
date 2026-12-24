using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TenantManagement.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>
/// Shared Tenant / Consumer seeding for Given steps; callers own SaveChangesAsync. Idempotent: seeding a
/// key brings its tenant and consumer along, and a step may name them again. Raises no events: only what the
/// scenario does may show up in the outbox.
/// </summary>
public static class TenantSeeding
{
    /// <summary>Seeds a tenant whose name defaults to its id.</summary>
    public static Tenant AddSeedTenant(
        this FunctionalTestContext ctx, string tenantId, TenantStatus status = TenantStatus.Active)
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = db.Tenants.Find(tenantId);
        if (tenant is null)
        {
            tenant = Tenant.Create(tenantId, tenantId, DateTimeOffset.UtcNow);
            db.Tenants.Add(tenant);
        }

        if (status == TenantStatus.Suspended && tenant.Status == TenantStatus.Active)
        {
            tenant.Suspend("seed", DateTimeOffset.UtcNow);
        }

        tenant.ClearDomainEvents();
        return tenant;
    }

    /// <summary>Seeds a consumer whose name defaults to its id.</summary>
    public static Consumer AddSeedConsumer(this FunctionalTestContext ctx, string consumerId, string tenantId)
    {
        var db = ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var consumer = db.Consumers.Find(consumerId);
        if (consumer is null)
        {
            consumer = Consumer.Create(consumerId, tenantId, consumerId, null, DateTimeOffset.UtcNow);
            db.Consumers.Add(consumer);
        }

        consumer.ClearDomainEvents();
        return consumer;
    }
}
