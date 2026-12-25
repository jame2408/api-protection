using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>validate-key → buffer → Redis sorted set and the ApiKeyUsage table.</summary>
[Collection(MessagingTestGroup.Name)]
public class TelemetryPipelineTests(MessagingFixture fixture)
{
    [Fact]
    public async Task ValidateKey_RecordsAttemptsOfTheIdentifiedKeyAndTouchesLastUsedAt()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = "tenant-telemetry" };
        var key = ctx.AddSeedKey($"key-{Guid.NewGuid():N}");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.SaveChangesAsync();
        var now = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateKeyValidatorToken());

        await ValidateAsync(client, ctx.SeededRawKeys.Values.Single(), "seed:read");
        await ValidateAsync(client, ctx.SeededRawKeys.Values.Single(), "seed:write");
        await fixture.Factory.Services.FlushTelemetryAsync();

        var samples = await fixture.Factory.Services.GetRequiredService<IUsageMetricsStore>()
            .ReadSamplesAsync(key.Id, now.AddMinutes(-1), now).ToListAsync();
        samples.Select(s => s.Success).Should().BeEquivalentTo([true, false]);
        samples.Should().OnlyContain(s => s.TenantId == "tenant-telemetry" && s.SourceIp == "10.0.0.7");
        var stored = await db.ApiKeyUsage.AsNoTracking().SingleAsync(u => u.KeyId == key.Id);
        stored.LastUsedAt.Should().Be(now);
    }

    [Fact]
    public async Task ValidateKey_DoesNotMakeAConcurrentRevocationConflict()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = "tenant-busy-key" };
        var seeded = ctx.AddSeedKey($"key-{Guid.NewGuid():N}");
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateKeyValidatorToken());

        using var operatorScope = fixture.Factory.Services.CreateScope();
        var repository = operatorScope.ServiceProvider.GetRequiredService<IApiKeyRepository>();
        var loaded = await repository.GetByIdAsync(seeded.Id, seeded.TenantId);
        await ValidateAsync(client, ctx.SeededRawKeys.Values.Single(), "seed:read");
        await fixture.Factory.Services.FlushTelemetryAsync();
        loaded!.Revoke("incident", new Actor(ActorType.User, "admin", "Admin"));
        var revoke = () => repository.UpdateAsync(loaded);

        await revoke.Should().NotThrowAsync("traffic must not block an emergency revocation");
    }

    private static async Task ValidateAsync(HttpClient client, string apiKey, string scope)
    {
        var response = await client.PostAsJsonAsync(
            "/api/internal/v1/validate-key",
            new { apiKey, sourceIp = "10.0.0.7", requestedScope = scope });
        response.EnsureSuccessStatusCode();
    }
}
