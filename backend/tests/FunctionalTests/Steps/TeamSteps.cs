using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TeamAccess.ChangeAdmins;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RegisterTeam;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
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
