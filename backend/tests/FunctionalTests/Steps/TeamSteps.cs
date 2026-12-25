using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TeamAccess.AssignScopeOwner;
using ApiKeyManagement.TeamAccess.ChangeAdmins;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterScope;
using ApiKeyManagement.TeamAccess.RegisterTeam;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>24_ManageTeams.feature.</summary>
[Binding]
public class TeamSteps(FunctionalTestContext ctx)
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

    [Given(@"租戶 ""([^""]*)"" 有尚未屬於任何團隊的 Consumer ""([^""]*)""")]
    public async Task GivenUnlinkedConsumer(string tenantId, string consumerId)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId);
        _ctx.AddSeedConsumer(consumerId, tenantId);
        await Db.SaveChangesAsync();
    }

    [When(@"操作者註冊團隊 ""([^""]*)""，Consumer 為 ""([^""]*)""，管理者為 ""([^""]*)""")]
    public Task WhenRegisteringTeam(string name, string consumerId, string admin)
        => CaptureAsync(_ctx.Client.PostAsJsonAsync(
            TeamsUrl, new RegisterTeamEndpoint.Request(name, consumerId, [admin])));

    [Given(@"租戶 ""([^""]*)"" 有下列團隊")]
    public async Task GivenTeams(string tenantId, DataTable table)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId);
        foreach (var row in table.Rows)
            _ctx.AddSeedTeam(row["team"], row["consumer"], row["admin"]);
        await Db.SaveChangesAsync();
    }

    [Then(@"回應為錯誤 (\d+) ([A-Z_]+(?::[a-z_]+)?)")]
    public void ThenError(int status, string code)
        => ProblemAssertions.RequireProblem(_ctx.Response!, _ctx.ResponseBody!, (HttpStatusCode)status, code);

    [When(@"操作者註冊團隊 ""([^""]*)""，Consumer 為 ""([^""]*)""，不指定管理者")]
    public Task WhenRegisteringTeamWithoutAdmins(string name, string consumerId)
        => CaptureAsync(_ctx.Client.PostAsJsonAsync(
            TeamsUrl, new RegisterTeamEndpoint.Request(name, consumerId, [])));

    [When(@"操作者將團隊 ""([^""]*)"" 的管理者改為 ""([^""]*)""")]
    public async Task WhenChangingAdmins(string name, string admin)
    {
        var team = await TeamNamedAsync(name);
        await CaptureAsync(_ctx.Client.PutAsJsonAsync(
            $"{TeamsUrl}/{team.Id}/admins", new ChangeAdminsEndpoint.Request([admin])));
    }

    [Then(@"團隊 ""([^""]*)"" 的管理者為 ""([^""]*)""")]
    public async Task ThenAdminsAre(string name, string admin)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        (await TeamNamedAsync(name)).AdminSubjects.Should().Equal(admin);
    }

    [Given(@"操作者為團隊管理者 ""([^""]*)""")]
    public async Task GivenTeamAdmin(string subject)
    {
        var teams = await Db.Teams.AsNoTracking().Where(t => t.TenantId == _ctx.CurrentTenantId).ToListAsync();
        var team = teams.Single(t => t.IsAdmin(subject));
        _ctx.AuthenticateAs(TestTokenFactory.CreateConsumerToken(
            sub: subject, tenantId: _ctx.CurrentTenantId, consumerId: team.ConsumerId));
    }

    [When(@"操作者為團隊 ""([^""]*)"" 註冊 scope ""([^""]*)""")]
    public async Task WhenRegisteringScope(string name, string scope)
    {
        var team = await TeamNamedAsync(name);
        await CaptureAsync(_ctx.Client.PostAsJsonAsync(
            $"{TeamsUrl}/{team.Id}/scopes", new RegisterScopeEndpoint.Request(scope)));
    }

    [Then(@"scope ""([^""]*)"" 屬於團隊 ""([^""]*)""")]
    public async Task ThenScopeOwnedBy(string scope, string name)
    {
        ((int)_ctx.Response!.StatusCode).Should().BeInRange(200, 201, _ctx.ResponseBody);
        var entry = await Db.ScopeRegistryEntries.AsNoTracking().SingleAsync(s => s.ScopeName == scope);
        entry.OwnerTeamId.Should().Be((await TeamNamedAsync(name)).Id);
    }

    [Given(@"Scope Registry 有無擁有者的 scope ""([^""]*)""")]
    public async Task GivenUnownedScope(string scope)
    {
        Db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(scope));
        await Db.SaveChangesAsync();
    }

    [When(@"操作者將 scope ""([^""]*)"" 的擁有者指派為團隊 ""([^""]*)""")]
    public async Task WhenAssigningOwner(string scope, string name)
    {
        var team = await TeamNamedAsync(name);
        await CaptureAsync(_ctx.Client.PutAsJsonAsync(
            $"/api/v1/admin/scopes/{scope}/owner", new AssignScopeOwnerEndpoint.Request(team.Id)));
    }

    [When(@"操作者查詢團隊列表")]
    public Task WhenListingTeams() => CaptureAsync(_ctx.Client.GetAsync(TeamsUrl));

    [Then(@"列表中團隊 ""([^""]*)"" 只有 id 與名稱")]
    public async Task ThenOnlyIdAndName(string name)
    {
        var team = await TeamNamedAsync(name);
        var row = ListedTeam(name);
        row.GetProperty("teamId").GetGuid().Should().Be(team.Id);
        row.GetProperty("consumerId").ValueKind.Should().Be(JsonValueKind.Null);
        row.GetProperty("adminSubjects").ValueKind.Should().Be(JsonValueKind.Null);
        row.GetProperty("isAdmin").GetBoolean().Should().BeFalse();
    }

    [Then(@"列表中團隊 ""([^""]*)"" 的管理者為 ""([^""]*)""")]
    public void ThenListedAdmins(string name, string admin)
    {
        var row = ListedTeam(name);
        row.GetProperty("adminSubjects").EnumerateArray().Select(a => a.GetString()).Should().Equal(admin);
        row.GetProperty("isAdmin").GetBoolean().Should().BeTrue();
    }

    private JsonElement ListedTeam(string name)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);

        return body.RootElement.GetProperty("data").EnumerateArray()
            .Single(t => t.GetProperty("name").GetString() == name)
            .Clone();
    }

    [Given(@"租戶 ""([^""]*)"" 的團隊擁有 scope ""([^""]*)""")]
    public async Task GivenScopeOfAnotherTenant(string tenantId, string scope)
    {
        var own = _ctx.CurrentTenantId;
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId);
        var team = _ctx.AddSeedTeam("outsiders", "consumer-out", "mallory");
        _ctx.CurrentTenantId = own;
        Db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(scope) { OwnerTeamId = team.Id });
        await Db.SaveChangesAsync();
    }

    [Then(@"團隊 ""([^""]*)"" 建立成功，管理者為 ""([^""]*)""")]
    public async Task ThenTeamCreated(string name, string admin)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created, _ctx.ResponseBody);
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);
        var team = await TeamNamedAsync(name);
        body.RootElement.GetProperty("teamId").GetGuid().Should().Be(team.Id);
        team.AdminSubjects.Should().Equal(admin);
    }

    [Then(@"團隊 ""([^""]*)"" 產生 (Team\w+) 事件")]
    public async Task ThenTeamEvent(string name, string eventType)
    {
        var team = await TeamNamedAsync(name);
        using var payload = Db.RequireOutboxEvent(eventType, team.Id);
        payload.RootElement.GetProperty("tenantId").GetString().Should().Be(_ctx.CurrentTenantId);
    }
}
