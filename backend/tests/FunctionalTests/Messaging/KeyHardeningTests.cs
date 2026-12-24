using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Key lifecycle hardening that no .feature scenario exercises.</summary>
[Collection(MessagingTestGroup.Name)]
public class KeyHardeningTests(MessagingFixture fixture)
{
    private static readonly string[] Allowlist = ["203.0.113.0/24"];

    [Fact]
    public async Task Rotation_CopiesTheAllowlistAndRateLimitToTheNewKey()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        var limit = new { quotaLimit = 5, quotaPeriod = "PT1M", rateLimit = 2, burstLimit = 3 };
        await ShouldSucceedAsync(client.PutAsJsonAsync(
            $"{seed.KeyUrl(key.Id)}/policy/ip-allowlist", new { ipAllowlist = Allowlist }));
        await ShouldSucceedAsync(client.PutAsJsonAsync($"{seed.KeyUrl(key.Id)}/policy/rate-limit", limit));

        using var rotated = await ReadAsync(client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { }));
        var successor = rotated.RootElement.GetProperty("newKey").GetProperty("keyId").GetGuid();

        using var policy = await ReadAsync(client.GetAsync($"{seed.KeyUrl(successor)}/policy"));
        policy.RootElement.GetProperty("ipAllowlist").EnumerateArray().Select(e => e.GetString())
            .Should().Equal(Allowlist);
        var copied = policy.RootElement.GetProperty("rateLimitConfig");
        copied.GetProperty("quotaLimit").GetInt32().Should().Be(5);
        copied.GetProperty("quotaPeriod").GetString().Should().Be("PT1M");
        copied.GetProperty("rateLimit").GetInt32().Should().Be(2);
        copied.GetProperty("burstLimit").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task Rotation_OfAKeyWithoutAPolicy_IsRefused()
    {
        var seed = await SeedAsync();
        using var client = PlatformClient();
        var key = await CreateKeyAsync(client, seed);
        await WithDbAsync(db => db.AccessPolicies.Where(p => p.KeyId == key.Id).ExecuteDeleteAsync());

        var response = await client.PostAsJsonAsync($"{seed.KeyUrl(key.Id)}/rotate", new { });

        await ShouldFailAsync(response, HttpStatusCode.Conflict, "POLICY_NOT_FOUND");
        await WithDbAsync(async db => (await db.ApiKeys.CountAsync(k => k.TenantId == seed.TenantId))
            .Should().Be(1));
    }

    private sealed record Seed(string TenantId, string ConsumerId, string Scope)
    {
        public string KeyUrl(Guid keyId) => $"/api/v1/tenants/{TenantId}/keys/{keyId}";
    }

    private sealed record CreatedKey(Guid Id, string Raw);

    private async Task<Seed> SeedAsync()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var seed = new Seed(tenantId, "c-" + tenantId, "read:" + tenantId);
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        ctx.AddSeedTenant(tenantId);
        ctx.AddSeedConsumer(seed.ConsumerId, tenantId);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ScopeRegistryEntries.Add(new(seed.Scope));
        await db.SaveChangesAsync();

        return seed;
    }

    private static async Task<CreatedKey> CreateKeyAsync(HttpClient client, Seed seed, string name = "key")
    {
        using var body = await ReadAsync(client.PostAsJsonAsync(
            $"/api/v1/tenants/{seed.TenantId}/consumers/{seed.ConsumerId}/keys",
            new
            {
                name,
                environment = "Production",
                scopes = new[] { seed.Scope },
                expiresAt = DateTimeOffset.UtcNow.AddDays(90),
            }));

        return new CreatedKey(
            body.RootElement.GetProperty("keyId").GetGuid(), body.RootElement.GetProperty("rawKey").GetString()!);
    }

    private HttpClient PlatformClient() => Client(TestTokenFactory.CreatePlatformAdminToken());

    private HttpClient Client(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<JsonDocument> ReadAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue("{0}: {1}", response.StatusCode, body);

        return JsonDocument.Parse(body);
    }

    private static async Task ShouldSucceedAsync(Task<HttpResponseMessage> request)
        => (await ReadAsync(request)).Dispose();

    private static async Task ShouldFailAsync(HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        using var document = JsonDocument.Parse(body);
        document.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode);
    }
}
