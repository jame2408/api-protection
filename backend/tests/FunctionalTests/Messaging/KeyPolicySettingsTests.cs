using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>The key validity and idle key settings (api-spec.md §3.7).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class KeyPolicySettingsTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Url = "/api/v1/admin/settings";

    private DateTimeOffset HostNow => fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

    // 單列設定是整個測試資料庫共用的。
    public Task InitializeAsync() => ResetAsync();

    public Task DisposeAsync() => ResetAsync();

    [Fact]
    public async Task TheDefaults_AndSavedValues_AreReturned()
    {
        using var client = Client();
        using var initial = JsonDocument.Parse(await client.GetStringAsync(Url));
        Values(initial.RootElement).Should().Be((365, 365, 30, 90, false));

        using var response = await client.PutAsJsonAsync(Url, Body(30, 10, 0, 0, true));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var saved = JsonDocument.Parse(await client.GetStringAsync(Url));
        Values(saved.RootElement).Should().Be((30, 10, 0, 0, true));
    }

    [Theory]
    [InlineData(1, 1, 90, 7)]
    [InlineData(365, 365, 1, 365)]
    public async Task TheEndsOfEachRange_AreAccepted(int production, int sandbox, int notice, int unused)
    {
        using var client = Client();

        using var response = await client.PutAsJsonAsync(Url, Body(production, sandbox, notice, unused, false));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("maxKeyValidityDaysProduction", null)]
    [InlineData("maxKeyValidityDaysSandbox", null)]
    [InlineData("keyExpiryNoticeDays", null)]
    [InlineData("unusedKeyNoticeDays", null)]
    [InlineData("suspendUnusedKeys", null)]
    [InlineData("maxKeyValidityDaysProduction", 0)]
    [InlineData("maxKeyValidityDaysProduction", 366)]
    [InlineData("maxKeyValidityDaysSandbox", 0)]
    [InlineData("maxKeyValidityDaysSandbox", 366)]
    [InlineData("keyExpiryNoticeDays", -1)]
    [InlineData("keyExpiryNoticeDays", 91)]
    [InlineData("unusedKeyNoticeDays", -1)]
    [InlineData("unusedKeyNoticeDays", 6)]
    [InlineData("unusedKeyNoticeDays", 366)]
    public async Task MissingOrOutOfRangeValues_AreRejected(string field, int? value)
    {
        using var client = Client();
        var body = JsonSerializer.SerializeToNode(Body(365, 365, 30, 90, false))!.AsObject();
        if (value is null)
            body.Remove(field);
        else
            body[field] = value.Value;

        using var response = await client.PutAsJsonAsync(Url, body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("errorCode").GetString().Should().Be("VALIDATION_ERROR:settings_invalid");
    }

    [Theory]
    [InlineData("Production", 30)]
    [InlineData("Sandbox", 10)]
    public async Task ANewKey_MayNotOutliveItsEnvironmentsMaximum(string environment, int maxDays)
    {
        using var client = Client();
        var keys = await SeedConsumerAsync();
        using (var saved = await client.PutAsJsonAsync(Url, Body(30, 10, 30, 90, false)))
            saved.StatusCode.Should().Be(HttpStatusCode.OK);

        using var tooLong = await CreateAsync(client, keys, environment, HostNow.AddDays(maxDays).AddSeconds(1));
        using var longest = await CreateAsync(client, keys, environment, HostNow.AddDays(maxDays));

        tooLong.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var problem = JsonDocument.Parse(await tooLong.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("errorCode").GetString().Should().Be("EXPIRES_AT_EXCEEDS_MAX");
        longest.StatusCode.Should().Be(HttpStatusCode.Created, await longest.Content.ReadAsStringAsync());
    }

    // 業主 2026-07-12 裁決：輪替沿用原到期日，不受事後調低的上限影響。
    [Fact]
    public async Task Rotation_KeepsTheOriginalExpiry_EvenAboveALoweredMaximum()
    {
        using var client = Client();
        var keys = await SeedConsumerAsync();
        var expiresAt = HostNow.AddDays(200);
        using var created = await CreateAsync(client, keys, "Production", expiresAt);
        using var key = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        using (var saved = await client.PutAsJsonAsync(Url, Body(30, 10, 30, 90, false)))
            saved.StatusCode.Should().Be(HttpStatusCode.OK);

        using var rotated = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{keys.TenantId}/keys/{key.RootElement.GetProperty("keyId").GetString()}/rotate",
            new { });

        rotated.IsSuccessStatusCode.Should().BeTrue(await rotated.Content.ReadAsStringAsync());
        using var scope = fixture.Factory.Services.CreateScope();
        var expiries = await scope.ServiceProvider.GetRequiredService<AppDbContext>().ApiKeys.AsNoTracking()
            .Where(k => k.TenantId == keys.TenantId)
            .Select(k => k.ExpiresAt)
            .ToListAsync();
        expiries.Should().HaveCount(2).And.AllSatisfy(
            e => e.Should().BeCloseTo(expiresAt, TimeSpan.FromMilliseconds(1)));
    }

    [Theory]
    [InlineData("PlatformAdmin")]
    [InlineData("SecurityAdmin")]
    [InlineData("TenantAdmin")]
    [InlineData("Consumer")]
    public async Task EveryPerson_MayReadTheKeyPolicy_AndOnlyThat(string role)
    {
        using var admin = Client();
        using (var saved = await admin.PutAsJsonAsync(Url, Body(30, 10, 30, 90, false)))
            saved.StatusCode.Should().Be(HttpStatusCode.OK);
        using var client = Client(role switch
        {
            "PlatformAdmin" => TestTokenFactory.CreatePlatformAdminToken(),
            "SecurityAdmin" => TestTokenFactory.CreateSecurityAdminToken(),
            "TenantAdmin" => TestTokenFactory.CreateTenantAdminToken(),
            _ => TestTokenFactory.CreateConsumerToken(),
        });

        using var response = await client.GetAsync("/api/v1/key-policy");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync())
            .Should().Be("""{"maxValidityDays":{"production":30,"sandbox":10}}""");
    }

    [Theory]
    [InlineData("KeyValidator")]
    [InlineData("LeakReporter")]
    [InlineData("KeyLocker")]
    [InlineData("System")]
    public async Task Machines_MayNotReadTheKeyPolicy(string role)
    {
        using var client = Client(role switch
        {
            "KeyValidator" => TestTokenFactory.CreateKeyValidatorToken(),
            "LeakReporter" => TestTokenFactory.CreateLeakReporterToken(),
            "KeyLocker" => TestTokenFactory.CreateKeyLockerToken(),
            _ => TestTokenFactory.CreateSystemToken(),
        });

        using var response = await client.GetAsync("/api/v1/key-policy");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static (int, int, int, int, bool) Values(JsonElement settings)
        => (settings.GetProperty("maxKeyValidityDaysProduction").GetInt32(),
            settings.GetProperty("maxKeyValidityDaysSandbox").GetInt32(),
            settings.GetProperty("keyExpiryNoticeDays").GetInt32(),
            settings.GetProperty("unusedKeyNoticeDays").GetInt32(),
            settings.GetProperty("suspendUnusedKeys").GetBoolean());

    private static object Body(int production, int sandbox, int notice, int unused, bool suspend)
        => new
        {
            maxGracePeriodDays = 7,
            suspendedTenantBlocksKeys = true,
            securityEventRetentionDays = 90,
            auditRetentionDays = 1095,
            managementRequestsPerMinute = 300,
            heavyOperationsPerMinute = 30,
            anonymousRequestsPerMinute = 60,
            maxKeyValidityDaysProduction = production,
            maxKeyValidityDaysSandbox = sandbox,
            keyExpiryNoticeDays = notice,
            unusedKeyNoticeDays = unused,
            suspendUnusedKeys = suspend,
            version = "0",
        };

    private sealed record Consumer(string TenantId, string ConsumerId, string Scope);

    private async Task<Consumer> SeedConsumerAsync()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var consumer = new Consumer(tenantId, "c-" + tenantId, "read:" + tenantId);
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        ctx.AddSeedTenant(tenantId);
        ctx.AddSeedConsumer(consumer.ConsumerId, tenantId);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ScopeRegistryEntries.Add(new(consumer.Scope));
        await db.SaveChangesAsync();

        return consumer;
    }

    private static Task<HttpResponseMessage> CreateAsync(
        HttpClient client, Consumer consumer, string environment, DateTimeOffset expiresAt)
        => client.PostAsJsonAsync(
            $"/api/v1/tenants/{consumer.TenantId}/consumers/{consumer.ConsumerId}/keys",
            new { name = $"key-{Guid.NewGuid():N}", environment, scopes = new[] { consumer.Scope }, expiresAt });

    private HttpClient Client(string? token = null)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", token ?? TestTokenFactory.CreatePlatformAdminToken());

        return client;
    }

    private async Task ResetAsync()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
            .ExecuteSqlRawAsync("""DELETE FROM "PlatformSettings" """);
    }
}
