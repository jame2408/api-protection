using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RequestAccess;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>25_AccessGrants.feature.</summary>
[Binding]
public class AccessGrantSteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private string TenantUrl => $"/api/v1/tenants/{_ctx.CurrentTenantId}";

    private Task<Team> TeamNamedAsync(string name)
        => Db.Teams.AsNoTracking().SingleAsync(t => t.Name == name && t.TenantId == _ctx.CurrentTenantId);

    private Task<AccessGrant> CurrentGrantAsync()
        => Db.AccessGrants.AsNoTracking().SingleAsync(g => g.Id == _ctx.CurrentGrantId);

    private static string[] Split(string scopes) => scopes.Split(',');

    private async Task CaptureAsync(Task<HttpResponseMessage> request)
    {
        _ctx.Response = await request;
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    [Given(@"團隊 ""([^""]*)"" 擁有 scope ""([^""]*)""")]
    public async Task GivenOwnedScope(string name, string scope)
    {
        var team = await TeamNamedAsync(name);
        Db.ScopeRegistryEntries.Add(new ScopeRegistryEntry(scope) { OwnerTeamId = team.Id });
        await Db.SaveChangesAsync();
    }

    [Given(@"""([^""]*)"" 向 ""([^""]*)"" 申請 scope ""([^""]*)"" 的授權狀態為 (Requested|Active)")]
    public async Task GivenGrant(string consumer, string provider, string scope, AccessGrantStatus status)
    {
        _ctx.AddSeedGrant(await TeamNamedAsync(provider), await TeamNamedAsync(consumer), scope, status);
        await Db.SaveChangesAsync();
    }

    [When(@"操作者代表團隊 ""([^""]*)"" 向 ""([^""]*)"" 申請 scope ""([^""]*)""")]
    public async Task WhenRequestingAccess(string consumer, string provider, string scopes)
    {
        var consumerTeam = await TeamNamedAsync(consumer);
        var providerTeam = await TeamNamedAsync(provider);
        await CaptureAsync(_ctx.Client.PostAsJsonAsync(
            $"{TenantUrl}/teams/{consumerTeam.Id}/access-requests",
            new RequestAccessEndpoint.Request(providerTeam.Id, Split(scopes), "整合需求")));

        if (_ctx.Response!.IsSuccessStatusCode)
        {
            using var body = JsonDocument.Parse(_ctx.ResponseBody!);
            _ctx.CurrentGrantId = body.RootElement.GetProperty("grantId").GetGuid();
        }
    }

    private Task PostToGrantAsync(string action, object? body = null)
        => CaptureAsync(body is null
            ? _ctx.Client.PostAsync($"{TenantUrl}/access-grants/{_ctx.CurrentGrantId}/{action}", null)
            : _ctx.Client.PostAsJsonAsync($"{TenantUrl}/access-grants/{_ctx.CurrentGrantId}/{action}", body));

    [When(@"操作者核准該授權")]
    public Task WhenApproving() => PostToGrantAsync("approve");

    [Then(@"授權狀態為 (Requested|Active|Rejected|Revoked)，scope 為 ""([^""]*)""")]
    public async Task ThenGrantScopes(AccessGrantStatus status, string scopes)
    {
        _ctx.Response!.IsSuccessStatusCode.Should().BeTrue(_ctx.ResponseBody);
        var grant = await CurrentGrantAsync();
        grant.Status.Should().Be(status);
        grant.Scopes.Should().Equal(Split(scopes));
    }

    [Then(@"該授權產生 (Access\w+) 事件")]
    public void ThenGrantEvent(string eventType)
    {
        using var payload = Db.RequireOutboxEvent(eventType, _ctx.CurrentGrantId);
        payload.RootElement.GetProperty("tenantId").GetString().Should().Be(_ctx.CurrentTenantId);
    }
}
