using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>validate-key → buffer → Redis sorted set and ApiKeys.LastUsedAt.</summary>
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
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateSystemToken());

        await ValidateAsync(client, ctx.SeededRawKeys.Values.Single(), "seed:read");
        await ValidateAsync(client, ctx.SeededRawKeys.Values.Single(), "seed:write");
        await fixture.Factory.Services.FlushTelemetryAsync();

        var samples = await fixture.Factory.Services.GetRequiredService<IUsageMetricsStore>()
            .GetSamplesAsync(key.Id, now.AddMinutes(-1), now);
        samples.Select(s => s.Success).Should().BeEquivalentTo([true, false]);
        samples.Should().OnlyContain(s => s.TenantId == "tenant-telemetry" && s.SourceIp == "10.0.0.7");
        var stored = await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == key.Id);
        stored.LastUsedAt.Should().Be(now);
    }

    private static async Task ValidateAsync(HttpClient client, string apiKey, string scope)
    {
        var response = await client.PostAsJsonAsync(
            "/api/internal/v1/validate-key",
            new { apiKey, sourceIp = "10.0.0.7", requestedScope = scope });
        response.EnsureSuccessStatusCode();
    }
}
