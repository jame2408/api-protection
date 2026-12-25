using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.FunctionalTests.Signatures;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>27_ManageScopes.feature.</summary>
[Binding]
public class ScopeSteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private string TeamsUrl => $"/api/v1/tenants/{_ctx.CurrentTenantId}/teams";

    private Task<Team> TeamNamedAsync(string name)
        => Db.Teams.AsNoTracking().SingleAsync(t => t.Name == name && t.TenantId == _ctx.CurrentTenantId);

    private async Task CaptureAsync(Task<HttpResponseMessage> request)
    {
        _ctx.Response = await request;
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private JsonElement Body
    {
        get
        {
            _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
            using var body = JsonDocument.Parse(_ctx.ResponseBody!);

            return body.RootElement.Clone();
        }
    }

    private void AuthenticateAsAdminOf(Team team, string subject)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateConsumerToken(
            sub: subject, tenantId: team.TenantId, consumerId: team.ConsumerId));

    [Given(@"團隊 ""([^""]*)"" 有待核可的 scope ""([^""]*)""")]
    public async Task GivenPendingScope(string name, string scope)
    {
        var team = await TeamNamedAsync(name);
        await Db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "ScopeRegistry" ("ScopeName", "OwnerTeamId", "Status")
            VALUES ({scope}, {team.Id}, 'Pending')
            """);
    }

    [Then(@"scope ""([^""]*)"" 的狀態為 (Pending|Approved)")]
    public async Task ThenScopeStatus(string scope, string status)
    {
        var stored = await Db.Database
            .SqlQuery<string>($"""SELECT "Status" AS "Value" FROM "ScopeRegistry" WHERE "ScopeName" = {scope}""")
            .ToListAsync();

        stored.Should().Equal(status);
    }

    [Then(@"團隊 ""([^""]*)"" 的 scope 依序為 ""([^""]*)""")]
    public async Task ThenTeamScopes(string name, string expected)
    {
        var team = await TeamNamedAsync(name);
        await CaptureAsync(_ctx.Client.GetAsync($"{TeamsUrl}/{team.Id}/scopes"));

        Body.GetProperty("data").EnumerateArray()
            .Select(s => $"{s.GetProperty("name").GetString()}={s.GetProperty("status").GetString()}")
            .Should().Equal(expected.Split(','));
    }

    [When(@"操作者核可 scope ""([^""]*)""")]
    public Task WhenApproving(string scope)
        => CaptureAsync(_ctx.Client.PostAsync($"/api/v1/admin/scopes/{scope}/approve", null));

    [When(@"操作者拒絕 scope ""([^""]*)""，原因為「([^」]*)」")]
    public Task WhenRejecting(string scope, string reason)
        => CaptureAsync(_ctx.Client.PostAsJsonAsync($"/api/v1/admin/scopes/{scope}/reject", new { reason }));

    [Then(@"scope ""([^""]*)"" 不存在")]
    public async Task ThenScopeGone(string scope)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.NoContent, _ctx.ResponseBody);
        (await Db.ScopeRegistryEntries.AsNoTracking().AnyAsync(s => s.ScopeName == scope)).Should().BeFalse();
    }

    [Then(@"團隊 ""([^""]*)"" 產生 scope 事件 (Scope\w+)")]
    public async Task ThenScopeEvent(string name, string eventType)
    {
        var team = await TeamNamedAsync(name);
        using var payload = Db.RequireOutboxEvent(eventType, team.Id);
        payload.RootElement.GetProperty("tenantId").GetString().Should().Be(team.TenantId);
    }

    [Then(@"團隊管理者 ""([^""]*)"" 可以用 scope ""([^""]*)"" 建立金鑰")]
    public async Task ThenAdminCanCreateKey(string subject, string scope)
    {
        var team = (await Db.Teams.AsNoTracking().ToListAsync()).Single(t => t.IsAdmin(subject));
        AuthenticateAsAdminOf(team, subject);

        // 核可的團隊 scope 預設需要簽章（ADR-037 §2），所以帶公鑰建立簽章金鑰。
        using var signer = new TestSigner();
        await CaptureAsync(_ctx.Client.PostAsJsonAsync(
            $"/api/v1/tenants/{team.TenantId}/consumers/{team.ConsumerId}/keys",
            new CreateApiKeyEndpoint.Request(
                "after-approval", "Production", [scope], DateTimeOffset.UtcNow.AddDays(30),
                PublicKey: signer.PublicKeyPem)));

        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created, _ctx.ResponseBody);
    }

    [Then(@"團隊管理者 ""([^""]*)"" 可以為團隊 ""([^""]*)"" 註冊 scope ""([^""]*)""")]
    public async Task ThenAdminCanRegister(string subject, string name, string scope)
    {
        var team = await TeamNamedAsync(name);
        AuthenticateAsAdminOf(team, subject);

        await CaptureAsync(_ctx.Client.PostAsJsonAsync($"{TeamsUrl}/{team.Id}/scopes", new { name = scope }));

        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created, _ctx.ResponseBody);
    }

    [When(@"操作者查詢 scope 登錄，條件為 ""([^""]*)""")]
    public Task WhenListingRegistrations(string query)
        => CaptureAsync(_ctx.Client.GetAsync($"/api/v1/admin/scopes?{query}"));

    [Then(@"scope 登錄依序為 ""([^""]*)""")]
    public void ThenRegistrations(string names)
        => Body.GetProperty("data").EnumerateArray().Select(s => s.GetProperty("name").GetString())
            .Should().Equal(names.Split(','));

    [Then(@"scope 登錄中 ""([^""]*)"" 的擁有團隊為 ""([^""]*)""，租戶為 ""([^""]*)""")]
    public async Task ThenRegistrationOwner(string scope, string name, string tenantId)
    {
        var team = await TeamNamedAsync(name);
        var row = Body.GetProperty("data").EnumerateArray()
            .Single(s => s.GetProperty("name").GetString() == scope);

        row.GetProperty("ownerTeamId").GetGuid().Should().Be(team.Id);
        row.GetProperty("ownerTeamName").GetString().Should().Be(name);
        row.GetProperty("ownerTenantId").GetString().Should().Be(tenantId);
    }

    [When(@"操作者收回 scope ""([^""]*)"" 的擁有者")]
    public Task WhenReclaiming(string scope)
        => CaptureAsync(_ctx.Client.PutAsJsonAsync(
            $"/api/v1/admin/scopes/{scope}/owner", new { teamId = (Guid?)null }));

    [When(@"操作者確認將 scope ""([^""]*)"" 的擁有者指派為團隊 ""([^""]*)""")]
    public async Task WhenForcingOwner(string scope, string name)
    {
        var team = await TeamNamedAsync(name);
        await CaptureAsync(_ctx.Client.PutAsJsonAsync(
            $"/api/v1/admin/scopes/{scope}/owner", new { teamId = team.Id, force = true }));
    }

    [Then(@"scope ""([^""]*)"" 沒有擁有者")]
    public async Task ThenUnowned(string scope)
        => (await Db.ScopeRegistryEntries.AsNoTracking().SingleAsync(s => s.ScopeName == scope))
            .OwnerTeamId.Should().BeNull();

    [Then(@"scope ""([^""]*)"" 的擁有團隊仍為 ""([^""]*)""")]
    public async Task ThenStillOwnedBy(string scope, string name)
        => (await Db.ScopeRegistryEntries.AsNoTracking().SingleAsync(s => s.ScopeName == scope))
            .OwnerTeamId.Should().Be((await TeamNamedAsync(name)).Id);

    [Then(@"回應指出受影響 (\d+) 把金鑰、(\d+) 個租戶")]
    public void ThenAffected(int keys, int tenants)
    {
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);
        body.RootElement.GetProperty("affectedKeys").GetInt32().Should().Be(keys);
        body.RootElement.GetProperty("affectedTenants").GetInt32().Should().Be(tenants);
    }
}
