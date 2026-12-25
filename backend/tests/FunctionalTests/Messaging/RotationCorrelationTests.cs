using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CompleteGracePeriod;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Integration spec §3: the end of a grace period belongs to the rotation that started it.</summary>
[Collection(MessagingTestGroup.Name)]
public class RotationCorrelationTests(MessagingFixture fixture)
{
    [Fact]
    public async Task GracePeriodExpiry_CarriesTheCorrelationIdOfItsRotation()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var keyId = await SeedKeyAsync(tenantId);
        var correlationId = Guid.NewGuid();
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreatePlatformAdminToken());
        client.DefaultRequestHeaders.Add("X-Correlation-Id", correlationId.ToString());
        using var rotated = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/keys/{keyId}/rotate", new { gracePeriod = "PT1H" });
        rotated.StatusCode.Should().Be(HttpStatusCode.OK);

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var past = scope.ServiceProvider.GetRequiredService<TimeProvider>()
            .GetUtcNow().AddSeconds(-1).ToUniversalTime();
        await db.ApiKeys.Where(k => k.Id == keyId)
            .ExecuteUpdateAsync(set => set.SetProperty(k => k.GraceDeadline, past));

        await scope.ServiceProvider.GetRequiredService<ICompleteGracePeriodScanHandler>().HandleAsync();

        var events = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.AggregateId == keyId.ToString())
            .ToDictionaryAsync(m => m.EventType, m => m.CorrelationId);
        events["KeyRotationInitiated"].Should().Be(correlationId);
        events["KeyGracePeriodExpired"].Should().Be(correlationId);
    }

    private async Task<Guid> SeedKeyAsync(string tenantId)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var key = ctx.AddSeedKey("rotating", consumerId: "c-" + tenantId);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return key.Id;
    }
}
