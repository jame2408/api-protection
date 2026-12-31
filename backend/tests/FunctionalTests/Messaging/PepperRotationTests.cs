using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Persistence.Repositories;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Replacing the pepper: hosts are restarted with a new pepper and the old one as previous.</summary>
[Collection(MessagingTestGroup.Name)]
public class PepperRotationTests(MessagingFixture fixture)
{
    private static readonly string PepperA = Pepper("rotation-test-pepper-A-32-bytes!");
    private static readonly string PepperB = Pepper("rotation-test-pepper-B-32-bytes!");
    private static readonly string PepperC = Pepper("rotation-test-pepper-C-32-bytes!");

    [Fact]
    public async Task ThePreviousPepper_KeepsOldKeysValid_UntilItIsRemoved()
    {
        await using var before = Host(PepperA);
        var (seed, old) = await CreateKeyAsync(before);

        await using var during = Host(PepperB, previous: PepperA);
        var (_, fresh) = await CreateKeyAsync(during);
        (await ValidateAsync(during, old)).Should().Be("valid");
        (await ValidateAsync(during, fresh)).Should().Be("valid");

        await using var after = Host(PepperB);
        (await ValidateAsync(after, fresh)).Should().Be("valid");
        (await ValidateAsync(after, old)).Should().Be("KEY_NOT_FOUND");

        await using var unrelated = Host(PepperB, previous: PepperC);
        (await ValidateAsync(unrelated, old)).Should().Be("KEY_NOT_FOUND");
    }

    [Fact]
    public async Task WithoutAPreviousPepper_EveryValidationLooksUpOnce()
    {
        var lookups = new Lookups();
        await using var host = Host(PepperA, lookups: lookups);
        var (_, known) = await CreateKeyAsync(host);

        (await ValidateAsync(host, known)).Should().Be("valid");
        lookups.Take().Should().Be(1);
        (await ValidateAsync(host, Unknown(host))).Should().Be("KEY_NOT_FOUND");
        lookups.Take().Should().Be(1);
    }

    [Fact]
    public async Task WithAPreviousPepper_OnlyKeysTheCurrentOneMissesLookUpTwice()
    {
        await using var before = Host(PepperA);
        var (_, old) = await CreateKeyAsync(before);
        var lookups = new Lookups();
        await using var host = Host(PepperB, previous: PepperA, lookups: lookups);
        var (_, fresh) = await CreateKeyAsync(host);

        (await ValidateAsync(host, fresh)).Should().Be("valid");
        lookups.Take().Should().Be(1);
        (await ValidateAsync(host, old)).Should().Be("valid");
        lookups.Take().Should().Be(2);
        (await ValidateAsync(host, Unknown(host))).Should().Be("KEY_NOT_FOUND");
        lookups.Take().Should().Be(2);
        (await ValidateAsync(host, "apk_not_a_key")).Should().Be("KEY_FORMAT_INVALID");
        lookups.Take().Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALeakReport_ReachesKeysOfBothPeppers(bool byRawKey)
    {
        await using var before = Host(PepperA);
        var (seed, old) = await CreateKeyAsync(before);
        await using var during = Host(PepperB, previous: PepperA);
        var (_, fresh) = await CreateKeyAsync(during, seed);

        using var client = Client(during, TestTokenFactory.CreateLeakReporterToken("secret-scanner"));
        foreach (var raw in byRawKey ? [old, fresh] : new[] { old })
        {
            var body = byRawKey
                ? (object)new { apiKey = raw }
                : new { prefix = raw[..raw.LastIndexOf('_', raw.Length - 6)] };
            using var response = await client.PostAsJsonAsync("/internal/security/leaked-keys", body);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await ValidateAsync(during, old)).Should().Be("KEY_REVOKED");
        (await ValidateAsync(during, fresh)).Should().Be("KEY_REVOKED");
    }

    [Fact]
    public async Task PepperUsage_CountsTheUsableKeysStillOnAnotherPepper()
    {
        await using var before = Host(PepperA);
        var (seed, first) = await CreateKeyAsync(before);
        await CreateKeyAsync(before, seed);
        await using var during = Host(PepperB, previous: PepperA);
        await CreateKeyAsync(during, seed);

        using var admin = Client(during, TestTokenFactory.CreatePlatformAdminToken("admin"));
        var (configured, ofTenant, body) = await UsageAsync(admin, seed.TenantId);
        configured.Should().BeTrue();
        ofTenant.Should().Be(2);
        body.Should().NotContain(PepperA).And.NotContain(PepperB);

        using var reporter = Client(during, TestTokenFactory.CreateLeakReporterToken("secret-scanner"));
        using var revoked = await reporter.PostAsJsonAsync("/internal/security/leaked-keys", new { apiKey = first });
        revoked.StatusCode.Should().Be(HttpStatusCode.OK);
        (await UsageAsync(admin, seed.TenantId)).OfTenant.Should().Be(1);

        await using var after = Host(PepperB);
        using var later = Client(after, TestTokenFactory.CreatePlatformAdminToken("admin"));
        (await UsageAsync(later, seed.TenantId)).Should()
            .Match<(bool Configured, int OfTenant, string Body)>(u => !u.Configured && u.OfTenant == 1);
    }

    [Fact]
    public async Task PepperUsage_IsNotForTenantRoles()
    {
        using var client = Client(fixture.Factory, TestTokenFactory.CreateTenantAdminToken("admin", "tenant-a"));

        using var response = await client.GetAsync("/api/v1/admin/pepper-usage");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static async Task<(bool Configured, int OfTenant, string Body)> UsageAsync(
        HttpClient client, string tenantId)
    {
        var body = await client.GetStringAsync("/api/v1/admin/pepper-usage");
        using var json = JsonDocument.Parse(body);
        var ofTenant = json.RootElement.GetProperty("tenants").EnumerateArray()
            .Where(t => t.GetProperty("tenantId").GetString() == tenantId)
            .Sum(t => t.GetProperty("keys").GetInt32());
        json.RootElement.GetProperty("keysNotOnCurrentPepper").GetInt32().Should().BeGreaterThanOrEqualTo(ofTenant);

        return (json.RootElement.GetProperty("previousPepperConfigured").GetBoolean(), ofTenant, body);
    }

    private static string Pepper(string text) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));

    private WebApplicationFactory<Program> Host(string pepper, string? previous = null, Lookups? lookups = null)
        => fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ApiKeyHashing:Pepper", pepper);
            builder.UseSetting("ApiKeyHashing:PreviousPepper", previous ?? string.Empty);
            if (lookups is not null)
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IKeyValidationReader>();
                    services.AddSingleton(lookups);
                    services.AddScoped<KeyValidationReader>();
                    services.AddScoped<IKeyValidationReader, CountingReader>();
                });
            }
        });

    private static async Task<(Owner Owner, string RawKey)> CreateKeyAsync(
        WebApplicationFactory<Program> host, Owner? owner = null)
    {
        if (owner is null)
        {
            using var scope = host.Services.CreateScope();
            var context = new FunctionalTestContext
            {
                ServiceScope = scope,
                CurrentTenantId = $"pepper-{Guid.NewGuid():N}",
            };
            context.AddSeedTenant(context.CurrentTenantId);
            context.AddSeedConsumer("pepper-consumer-" + context.CurrentTenantId, context.CurrentTenantId);
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
            owner = new Owner(context.CurrentTenantId, "pepper-consumer-" + context.CurrentTenantId);
        }

        using var keyScope = host.Services.CreateScope();
        var keys = new FunctionalTestContext { ServiceScope = keyScope, CurrentTenantId = owner.TenantId };
        var alias = $"key-{Guid.NewGuid():N}";
        keys.AddSeedKey(alias, consumerId: owner.ConsumerId);
        await keyScope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return (owner, keys.SeededRawKeys[alias]);
    }

    private static string Unknown(WebApplicationFactory<Program> host)
        => ApiKey.Create(
            "consumer", "tenant-a", "unpersisted", "Production", ["seed:read"], DateTimeOffset.UtcNow.AddDays(1),
            Guid.NewGuid(), host.Services.GetRequiredService<IApiKeyHasher>()).rawKey;

    private static HttpClient Client(WebApplicationFactory<Program> host, string token)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<string> ValidateAsync(WebApplicationFactory<Program> host, string rawKey)
    {
        using var client = Client(host, TestTokenFactory.CreateKeyValidatorToken("gateway"));
        using var response = await client.PostAsJsonAsync(
            "/api/internal/v1/validate-key",
            new { apiKey = rawKey, sourceIp = "203.0.113.9", requestedScope = "seed:read", environment = "Production" });
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return json.RootElement.GetProperty("valid").GetBoolean()
            ? "valid"
            : json.RootElement.GetProperty("errorCode").GetString()!;
    }

    private sealed record Owner(string TenantId, string ConsumerId);

    private sealed class Lookups
    {
        private int _count;

        public void Add() => Interlocked.Increment(ref _count);

        public int Take() => Interlocked.Exchange(ref _count, 0);
    }

    private sealed class CountingReader(KeyValidationReader inner, Lookups lookups) : IKeyValidationReader
    {
        public Task<KeyValidationView?> FindByHashAsync(string keyHash, CancellationToken cancel = default)
        {
            lookups.Add();
            return inner.FindByHashAsync(keyHash, cancel);
        }

        public Task<KeyValidationView?> FindByIdAsync(Guid keyId, CancellationToken cancel = default)
        {
            lookups.Add();
            return inner.FindByIdAsync(keyId, cancel);
        }
    }
}
