using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Rejections of the grant workflow that no .feature scenario exercises.</summary>
[Collection(MessagingTestGroup.Name)]
public class AccessGrantApiTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData("approve")]
    [InlineData("amend")]
    [InlineData("revoke")]
    public async Task UnknownGrant_IsNotFound(string action)
    {
        var seeded = await SeedGrantAsync(AccessGrantStatus.Active);
        using var client = Client(TestTokenFactory.CreatePlatformAdminToken());

        var response = await PostAsync(client, seeded, Guid.NewGuid(), action, seeded.Scope);

        response.Should().Be((HttpStatusCode.NotFound, "NOT_FOUND"));
    }

    [Theory]
    [InlineData("provider-admin", "approve", "", HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION")]
    [InlineData("provider-admin", "reject", "why", HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION")]
    [InlineData("provider-admin", "approve-amendment", "", HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION")]
    [InlineData("provider-admin", "reject-amendment", "why", HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION")]
    [InlineData("provider-admin", "revoke", " ", HttpStatusCode.BadRequest, "VALIDATION_ERROR:reason_empty")]
    [InlineData("consumer-admin", "revoke", "why", HttpStatusCode.Forbidden, "FORBIDDEN")]
    public async Task ActiveGrant_RejectsWhatItsStateAndActorDoNotAllow(
        string actor, string action, string reason, HttpStatusCode status, string errorCode)
    {
        var seeded = await SeedGrantAsync(AccessGrantStatus.Active);
        using var client = Member(seeded, actor);

        var response = await PostAsync(client, seeded, seeded.GrantId, action, reason);

        response.Should().Be((status, errorCode));
    }

    [Fact]
    public async Task Amendments_MustChangeTheScopesWithinWhatTheProviderOwns()
    {
        var seeded = await SeedGrantAsync(AccessGrantStatus.Active);
        using var client = Member(seeded, "consumer-admin");

        (await PostAsync(client, seeded, seeded.GrantId, "amend", seeded.Scope))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:scopes_unchanged"));
        (await PostAsync(client, seeded, seeded.GrantId, "amend", "not:owned"))
            .Should().Be((HttpStatusCode.UnprocessableEntity, "SCOPE_NOT_OWNED_BY_PROVIDER"));
        (await PostAsync(client, seeded, seeded.GrantId, "amend", ""))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:scopes_empty"));
    }

    [Fact]
    public async Task RevokingARequest_IsNotAllowed()
    {
        var seeded = await SeedGrantAsync(AccessGrantStatus.Requested);
        using var client = Client(TestTokenFactory.CreateSecurityAdminToken());

        (await PostAsync(client, seeded, seeded.GrantId, "revoke", "why"))
            .Should().Be((HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION"));
    }

    [Fact]
    public async Task Grants_CanBeFilteredAndReadByWhoeverTheyConcern()
    {
        var seeded = await SeedGrantAsync(AccessGrantStatus.Active);
        using var member = Member(seeded, "consumer-admin");
        using var security = Client(TestTokenFactory.CreateSecurityAdminToken());
        var url = $"/api/v1/tenants/{seeded.TenantId}/access-grants";

        using var grant = await GetAsync(member, $"{url}/{seeded.GrantId}");
        var provider = grant.RootElement.GetProperty("providerTeamId").GetGuid();
        var consumer = grant.RootElement.GetProperty("consumerTeamId").GetGuid();
        using var matching = await GetAsync(
            security, $"{url}?providerTeamId={provider}&consumerTeamId={consumer}&status=Active");
        using var other = await GetAsync(security, $"{url}?status=Revoked");

        grant.RootElement.GetProperty("isConsumerAdmin").GetBoolean().Should().BeTrue();
        matching.RootElement.GetProperty("data").GetArrayLength().Should().Be(1);
        other.RootElement.GetProperty("data").GetArrayLength().Should().Be(0);
        (await security.GetAsync($"{url}/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await security.GetAsync($"{url}?pageSize=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static async Task<JsonDocument> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<(HttpStatusCode, string?)> PostAsync(
        HttpClient client, Seeded seeded, Guid grantId, string action, string value)
    {
        // 同一個 body 供所有動作使用：端點只讀它認得的欄位。
        var body = new { reason = value, scopes = value.Split(',', StringSplitOptions.RemoveEmptyEntries) };
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{seeded.TenantId}/access-grants/{grantId}/{action}", body);
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);

        return (response.StatusCode,
            document.RootElement.TryGetProperty("errorCode", out var code) ? code.GetString() : null);
    }

    private HttpClient Member(Seeded seeded, string subject)
        => Client(TestTokenFactory.CreateConsumerToken(
            sub: subject, tenantId: seeded.TenantId,
            consumerId: (subject == "provider-admin" ? "p-" : "c-") + seeded.TenantId));

    private HttpClient Client(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private async Task<Seeded> SeedGrantAsync(AccessGrantStatus status)
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var scopeName = $"read:{tenantId}";
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.AddSeedTenant(tenantId);
        var provider = ctx.AddSeedTeam("provider", "p-" + tenantId, "provider-admin");
        var consumer = ctx.AddSeedTeam("consumer", "c-" + tenantId, "consumer-admin");
        db.ScopeRegistryEntries.Add(new(scopeName) { OwnerTeamId = provider.Id });
        var grant = ctx.AddSeedGrant(provider, consumer, scopeName, status);
        await db.SaveChangesAsync();

        return new Seeded(tenantId, grant.Id, scopeName);
    }

    private sealed record Seeded(string TenantId, Guid GrantId, string Scope);
}
