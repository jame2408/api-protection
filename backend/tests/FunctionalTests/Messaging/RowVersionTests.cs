using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Two writers that read the same row: the second one is refused (ADR-033 §3).</summary>
[Collection(MessagingTestGroup.Name)]
public class RowVersionTests(MessagingFixture fixture)
{
    [Fact]
    public Task Tenant() => AssertStaleWriteIsRefusedAsync(
        async (db, seed) => await db.Tenants.SingleAsync(t => t.Id == seed.TenantId),
        tenant => tenant.Suspend("first", DateTimeOffset.UtcNow),
        tenant => tenant.Suspend("second", DateTimeOffset.UtcNow));

    [Fact]
    public Task Consumer() => AssertStaleWriteIsRefusedAsync(
        async (db, seed) => await db.Consumers.SingleAsync(c => c.TenantId == seed.TenantId),
        consumer => consumer.Update(consumer.Name, "first", DateTimeOffset.UtcNow),
        consumer => consumer.Update(consumer.Name, "second", DateTimeOffset.UtcNow));

    [Fact]
    public Task IpAllowlist() => AssertStaleWriteIsRefusedAsync(
        async (db, seed) => await db.AccessPolicies.SingleAsync(p => p.KeyId == seed.KeyId),
        policy => policy.UpdateIpAllowlist([Range("10.0.0.0/8")], DateTimeOffset.UtcNow),
        policy => policy.UpdateIpAllowlist([Range("192.168.0.0/16")], DateTimeOffset.UtcNow));

    // RateLimitConfig 是同一列上的 owned type，只改它也要比對版本。
    [Fact]
    public Task RateLimit() => AssertStaleWriteIsRefusedAsync(
        async (db, seed) => await db.AccessPolicies.SingleAsync(p => p.KeyId == seed.KeyId),
        policy => policy.UpdateRateLimit(Limit(10), DateTimeOffset.UtcNow),
        policy => policy.UpdateRateLimit(Limit(20), DateTimeOffset.UtcNow));

    [Fact]
    public Task SecurityAlert() => AssertStaleWriteIsRefusedAsync(
        async (db, seed) => await db.SecurityAlerts.SingleAsync(a => a.Id == seed.AlertId),
        alert => alert.Acknowledge("first", DateTimeOffset.UtcNow),
        alert => alert.Resolve("second", "done", DateTimeOffset.UtcNow));

    [Fact]
    public Task DetectionRule() => AssertStaleWriteIsRefusedAsync(
        async (db, seed) => await db.DetectionRules.SingleAsync(r => r.Id == seed.RuleId),
        rule => rule.SetActive(false, DateTimeOffset.UtcNow),
        rule => rule.SetActive(false, DateTimeOffset.UtcNow));

    private static AccessPolicy.Domain.CidrRange Range(string cidr) => AccessPolicy.Domain.CidrRange.Parse(cidr).Value;

    private static AccessPolicy.Domain.RateLimitConfig Limit(int rate) =>
        AccessPolicy.Domain.RateLimitConfig.Create(10000, "PT1H", rate, 150).Value;

    private sealed record Seed(string TenantId, Guid KeyId, Guid AlertId, Guid RuleId);

    private async Task AssertStaleWriteIsRefusedAsync<T>(
        Func<AppDbContext, Seed, Task<T>> load, Action<T> first, Action<T> second)
    {
        var seed = await SeedAsync();
        using var firstScope = fixture.Factory.Services.CreateScope();
        using var secondScope = fixture.Factory.Services.CreateScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var firstCopy = await load(firstDb, seed);
        var secondCopy = await load(secondDb, seed);

        first(firstCopy);
        await firstDb.SaveChangesAsync();
        second(secondCopy);
        var stale = () => secondDb.SaveChangesAsync();

        await stale.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    private async Task<Seed> SeedAsync()
    {
        var tenantId = $"version-{Guid.NewGuid():N}";
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.AddSeedTenant(tenantId);
        ctx.AddSeedConsumer("c-" + tenantId, tenantId);
        var key = ctx.AddSeedKey("versioned");
        var rule = Monitoring.Domain.DetectionRule.Create(
            $"rule-{tenantId}",
            new RuleCondition(
                MetricType.AuthFailureRate, TimeSpan.FromMinutes(5), RuleOperator.Gt,
                new RuleThreshold(ThresholdType.Static, 50)),
            RuleAction.Lock, TimeSpan.FromMinutes(5), DateTimeOffset.UtcNow);
        db.DetectionRules.Add(rule);
        var alert = Monitoring.Domain.SecurityAlert.Raise(
            tenantId, rule.Id, key.Id, Severity.High,
            new AlertDetails("REQUEST_RATE", 1, 2, TimeSpan.FromMinutes(5)), DateTimeOffset.UtcNow);
        db.SecurityAlerts.Add(alert);
        await db.SaveChangesAsync();

        return new Seed(tenantId, key.Id, alert.Id, rule.Id);
    }
}
