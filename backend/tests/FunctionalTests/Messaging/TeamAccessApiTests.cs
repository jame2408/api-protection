using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Branches of api-spec.md §3.6 that no .feature scenario exercises.</summary>
[Collection(MessagingTestGroup.Name)]
public class TeamAccessApiTests(MessagingFixture fixture)
{
    private static readonly string[] OtherAdmins = ["admin-2"];

    [Fact]
    public async Task Teams_CanBeReadWithTheirScopes()
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        using var client = Client(TestTokenFactory.CreateConsumerToken(
            sub: "admin-1", tenantId: tenantId, consumerId: "c-" + tenantId));
        var teamUrl = $"/api/v1/tenants/{tenantId}/teams/{teamId}";
        var scope = $"read:{tenantId}";
        (await client.PostAsJsonAsync($"{teamUrl}/scopes", new { name = scope }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        using var team = await GetAsync(client, teamUrl);
        using var scopes = await GetAsync(client, $"{teamUrl}/scopes");

        team.RootElement.GetProperty("isAdmin").GetBoolean().Should().BeTrue();
        team.RootElement.GetProperty("adminSubjects").EnumerateArray().Should().ContainSingle();
        scopes.RootElement.GetProperty("data").EnumerateArray()
            .Select(s => (s.GetProperty("name").GetString(), s.GetProperty("status").GetString()))
            .Should().Equal((scope, "Pending"));
    }

    [Fact]
    public async Task UnknownTeam_IsNotFound()
    {
        var (tenantId, _) = await SeedTeamAsync();
        using var client = Client(TestTokenFactory.CreatePlatformAdminToken());
        var unknown = $"/api/v1/tenants/{tenantId}/teams/{Guid.NewGuid()}";

        (await client.GetAsync(unknown)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"{unknown}/scopes")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PutAsJsonAsync($"{unknown}/admins", new { adminSubjects = Array.Empty<string>() }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync($"{unknown}/scopes", new { name = "a:b" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"/api/v1/tenants/{tenantId}/teams?pageSize=0"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("  ", "a", "VALIDATION_ERROR:name_invalid")]
    [InlineData("seeded", "a", "TEAM_NAME_DUPLICATE")]
    [InlineData("other", " ", "VALIDATION_ERROR:admin_invalid")]
    public async Task RegisteringATeam_ValidatesItsInput(string name, string admin, string errorCode)
    {
        var (tenantId, _) = await SeedTeamAsync();
        await SeedConsumerAsync(tenantId, "free-" + tenantId);
        using var client = Client(TestTokenFactory.CreateTenantAdminToken(tenantId: tenantId));

        var response = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/teams",
            new { name, consumerId = "free-" + tenantId, adminSubjects = new[] { admin } });

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode);
    }

    [Theory]
    [InlineData("unknown-consumer", 1, "CONSUMER_NOT_FOUND")]
    [InlineData("suspended-tenant", 1, "TENANT_SUSPENDED")]
    [InlineData("free", 51, "VALIDATION_ERROR:admins_too_many")]
    public async Task RegisteringATeam_NeedsAUsableConsumer_AndAtMost50Admins(
        string consumer, int admins, string errorCode)
    {
        var (tenantId, _) = await SeedTeamAsync();
        await SeedConsumerAsync(tenantId, "free-" + tenantId);
        if (consumer == "suspended-tenant")
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Tenants.FindAsync(tenantId))!.Suspend("test", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
        }

        using var client = Client(TestTokenFactory.CreatePlatformAdminToken());

        var response = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/teams",
            new
            {
                name = "other",
                consumerId = consumer == "unknown-consumer" ? "nobody" : "free-" + tenantId,
                adminSubjects = Enumerable.Range(0, admins).Select(i => $"admin-{i}"),
            });

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode);
    }

    [Theory]
    [InlineData(0, "a", "VALIDATION_ERROR:admins_empty")]
    [InlineData(51, "a", "VALIDATION_ERROR:admins_too_many")]
    [InlineData(1, " ", "VALIDATION_ERROR:admin_invalid")]
    public async Task ChangingAdmins_ValidatesTheList(int count, string subject, string errorCode)
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        using var client = Client(TestTokenFactory.CreatePlatformAdminToken());

        var response = await client.PutAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/teams/{teamId}/admins",
            new { adminSubjects = Enumerable.Repeat(subject, count) });

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode);
    }

    [Fact]
    public async Task AssigningAnOwner_RejectsUnknownScopesAndTeams_AndRepeatingItChangesNothing()
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        using var client = Client(TestTokenFactory.CreatePlatformAdminToken());
        var scope = $"legacy:{tenantId}";
        await SeedScopeAsync(scope);
        Task<HttpResponseMessage> Assign(string name, Guid team)
            => client.PutAsJsonAsync($"/api/v1/admin/scopes/{name}/owner", new { teamId = team });

        (await Assign("no:such", teamId)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Assign(scope, Guid.NewGuid())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Assign(scope, teamId)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Assign(scope, teamId)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ReviewingAScope_AcceptsOnlyPendingOnes()
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        using var platform = Client(TestTokenFactory.CreatePlatformAdminToken());
        var approved = $"approved:{tenantId}";
        var pending = $"pending:{tenantId}";
        await SeedScopeAsync(approved, teamId);
        await SeedScopeAsync(pending, teamId, ScopeStatus.Pending);

        foreach (var (verb, name, expected) in new[]
                 {
                     ("approve", "no:such", HttpStatusCode.NotFound),
                     ("reject", "no:such", HttpStatusCode.NotFound),
                     ("reject", approved, HttpStatusCode.Conflict),
                 })
        {
            var response = await platform.PostAsJsonAsync($"/api/v1/admin/scopes/{name}/{verb}", new { reason = "x" });
            response.StatusCode.Should().Be(expected, "{0} {1}", verb, name);
        }

        var longReason = await platform.PostAsJsonAsync(
            $"/api/v1/admin/scopes/{pending}/reject", new { reason = new string('a', 1001) });
        longReason.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        foreach (var (name, expected) in new[]
                 {
                     ("no:such", HttpStatusCode.NotFound),
                     (pending, HttpStatusCode.Conflict),
                 })
        {
            var requirement = await platform.PutAsJsonAsync(
                $"/api/v1/admin/scopes/{name}/signature-requirement", new { required = true });
            requirement.StatusCode.Should().Be(expected, name);
        }

        var owner = await platform.PutAsJsonAsync(
            $"/api/v1/admin/scopes/{pending}/owner", new { teamId = (Guid?)null });
        owner.StatusCode.Should().Be(HttpStatusCode.Conflict, "a pending scope is approved or rejected, not moved");
    }

    [Fact]
    public async Task ChangingAnOwner_NeedsTheTeamIdSpelledOut()
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        using var platform = Client(TestTokenFactory.CreatePlatformAdminToken());
        var scope = $"kept:{tenantId}";
        await SeedScopeAsync(scope, teamId);

        var response = await platform.PutAsJsonAsync($"/api/v1/admin/scopes/{scope}/owner", new { force = true });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ScopeRegistrations_ArePagedByName_AndFilteredByPartOfIt()
    {
        var (tenantId, _) = await SeedTeamAsync();
        using var platform = Client(TestTokenFactory.CreatePlatformAdminToken());
        foreach (var name in new[] { "c", "a", "b" })
            await SeedScopeAsync($"{name}:page-{tenantId}");
        var url = $"/api/v1/admin/scopes?name=PAGE-{tenantId}&pageSize=2";

        using var first = await GetAsync(platform, url);
        var cursor = first.RootElement.GetProperty("pagination").GetProperty("nextCursor").GetString();
        using var second = await GetAsync(platform, $"{url}&cursor={cursor}");

        first.RootElement.GetProperty("pagination").GetProperty("totalCount").GetInt32().Should().Be(3);
        new[] { first, second }
            .SelectMany(page => page.RootElement.GetProperty("data").EnumerateArray())
            .Select(s => s.GetProperty("name").GetString())
            .Should().Equal($"a:page-{tenantId}", $"b:page-{tenantId}", $"c:page-{tenantId}");
        (await platform.GetAsync("/api/v1/admin/scopes?pageSize=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("unknown-consumer", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("unknown-provider", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("self", HttpStatusCode.BadRequest, "VALIDATION_ERROR:self_request")]
    [InlineData("no-justification", HttpStatusCode.BadRequest, "VALIDATION_ERROR:justification_empty")]
    [InlineData("no-scopes", HttpStatusCode.BadRequest, "VALIDATION_ERROR:scopes_empty")]
    [InlineData("long-justification", HttpStatusCode.BadRequest, "VALIDATION_ERROR:justification_too_long")]
    [InlineData("many-scopes", HttpStatusCode.BadRequest, "VALIDATION_ERROR:scopes_too_many")]
    public async Task RequestingAccess_ValidatesItsInput(string flaw, HttpStatusCode status, string errorCode)
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        await SeedConsumerAsync(tenantId, "free-" + tenantId);
        using var client = Client(TestTokenFactory.CreateConsumerToken(
            sub: "admin-1", tenantId: tenantId, consumerId: "c-" + tenantId));
        using var admin = Client(TestTokenFactory.CreateTenantAdminToken(tenantId: tenantId));
        var created = await admin.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/teams",
            new { name = "provider", consumerId = "free-" + tenantId, adminSubjects = OtherAdmins });
        using var provider = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var providerId = provider.RootElement.GetProperty("teamId").GetGuid();

        await SeedScopeAsync("a:b-" + tenantId, providerId);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/teams/{(flaw == "unknown-consumer" ? Guid.NewGuid() : teamId)}/access-requests",
            new
            {
                providerTeamId = flaw switch { "unknown-provider" => Guid.NewGuid(), "self" => teamId, _ => providerId },
                scopes = flaw switch
                {
                    "no-scopes" => [],
                    "many-scopes" => Enumerable.Range(0, 101).Select(i => $"limit:{i}").ToArray(),
                    _ => new[] { "a:b-" + tenantId },
                },
                justification = flaw switch
                {
                    "no-justification" => " ",
                    "long-justification" => new string('a', 1001),
                    _ => "why",
                }
            });

        response.StatusCode.Should().Be(status);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("errorCode").GetString().Should().Be(errorCode);
    }

    [Fact]
    public async Task PlatformRoles_SeeEveryScope_AndANameTakenElsewhereDoesNotSayWhose()
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        var (otherTenantId, otherTeamId) = await SeedTeamAsync();
        var scope = $"theirs:{otherTenantId}";
        await SeedScopeAsync(scope, otherTeamId);
        using var security = Client(TestTokenFactory.CreateSecurityAdminToken());
        using var member = Client(TestTokenFactory.CreateConsumerToken(
            sub: "admin-1", tenantId: tenantId, consumerId: "c-" + tenantId));

        using var all = await GetAsync(security, "/api/v1/scopes");
        using var visible = await GetAsync(member, "/api/v1/scopes");
        var taken = await member.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/teams/{teamId}/scopes", new { name = scope });
        var body = await taken.Content.ReadAsStringAsync();

        all.RootElement.GetProperty("data").EnumerateArray().Select(s => s.GetProperty("name").GetString()).Should().Contain(scope);
        visible.RootElement.GetProperty("data").EnumerateArray().Select(s => s.GetProperty("name").GetString()).Should().NotContain(scope);
        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        body.Should().NotContain(otherTenantId).And.NotContain(otherTeamId.ToString(), "the owner is not disclosed");
    }

    /// <summary>The reviewer's choice is the part of an approval an auditor asks about.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(false, false)]
    public async Task ApprovingAScope_PublishesWhetherItRequiresASignature(bool? requested, bool expected)
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        using var platform = Client(TestTokenFactory.CreatePlatformAdminToken());
        var pending = $"signed:{tenantId}";
        await SeedScopeAsync(pending, teamId, ScopeStatus.Pending);

        var response = await platform.PostAsJsonAsync(
            $"/api/v1/admin/scopes/{pending}/approve",
            requested is { } required ? new { requiresSignature = required } : (object)new { });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var scope = fixture.Factory.Services.CreateScope();
        var message = await scope.ServiceProvider.GetRequiredService<AppDbContext>().OutboxMessages
            .SingleAsync(m => m.EventType == "ScopeApproved" && m.TenantId == tenantId);
        using var payload = JsonDocument.Parse(message.Payload);
        payload.RootElement.GetProperty("requiresSignature").GetBoolean().Should().Be(expected);
    }

    /// <summary>
    /// A pending name is taken for the whole platform, so what one tenant can hold unreviewed is bounded.
    /// </summary>
    [Fact]
    public async Task PendingScopes_AreLimitedPerTenant_UntilTheyAreReviewed()
    {
        var (tenantId, teamId) = await SeedTeamAsync();
        var siblingId = await SeedSiblingTeamAsync(tenantId);
        var (otherTenantId, otherTeamId) = await SeedTeamAsync();
        await SeedPendingScopesAsync(tenantId, teamId, 25, "a");
        await SeedPendingScopesAsync(tenantId, siblingId, 24, "b");
        await SeedScopeAsync($"approved:{tenantId}", teamId);
        using var member = Client(TestTokenFactory.CreateConsumerToken(
            sub: "admin-1", tenantId: tenantId, consumerId: "c-" + tenantId));
        using var other = Client(TestTokenFactory.CreateConsumerToken(
            sub: "admin-1", tenantId: otherTenantId, consumerId: "c-" + otherTenantId));
        using var platform = Client(TestTokenFactory.CreatePlatformAdminToken());
        var url = $"/api/v1/tenants/{tenantId}/teams/{teamId}/scopes";

        var last = await member.PostAsJsonAsync(url, new { name = $"last:{tenantId}" });
        var refused = await member.PostAsJsonAsync(url, new { name = $"more:{tenantId}" });
        var elsewhere = await other.PostAsJsonAsync(
            $"/api/v1/tenants/{otherTenantId}/teams/{otherTeamId}/scopes", new { name = $"mine:{otherTenantId}" });
        var approval = await platform.PostAsJsonAsync($"/api/v1/admin/scopes/last:{tenantId}/approve", new { });
        var afterReview = await member.PostAsJsonAsync(url, new { name = $"more:{tenantId}" });

        last.StatusCode.Should().Be(HttpStatusCode.Created, "approved scopes do not count");
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("\"SCOPE_PENDING_LIMIT_EXCEEDED\"");
        elsewhere.StatusCode.Should().Be(HttpStatusCode.Created);
        approval.StatusCode.Should().Be(HttpStatusCode.OK);
        afterReview.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task<Guid> SeedSiblingTeamAsync(string tenantId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var team = ctx.AddSeedTeam("sibling", "s-" + tenantId, "admin-1");
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return team.Id;
    }

    private async Task SeedPendingScopesAsync(string tenantId, Guid teamId, int count, string prefix)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ScopeRegistryEntries.AddRange(Enumerable.Range(0, count).Select(
            i => new ScopeRegistryEntry($"{prefix}{i}:{tenantId}")
            {
                OwnerTeamId = teamId,
                Status = ScopeStatus.Pending,
            }));
        await db.SaveChangesAsync();
    }

    private static async Task<JsonDocument> GetAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private HttpClient Client(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private async Task<(string TenantId, Guid TeamId)> SeedTeamAsync()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        ctx.AddSeedTenant(tenantId);
        var team = ctx.AddSeedTeam("seeded", "c-" + tenantId, "admin-1");
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return (tenantId, team.Id);
    }

    private async Task SeedConsumerAsync(string tenantId, string consumerId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        ctx.AddSeedConsumer(consumerId, tenantId);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
    }

    private async Task SeedScopeAsync(
        string name, Guid? ownerTeamId = null, ScopeStatus status = ScopeStatus.Approved)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ScopeRegistryEntries.Add(new(name) { OwnerTeamId = ownerTeamId, Status = status });
        await db.SaveChangesAsync();
    }
}
