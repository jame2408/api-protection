using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TeamAccess.DecideAccessGrant;
using ApiKeyManagement.TeamAccess.Domain;
using ApiKeyManagement.TeamAccess.RequestAccess;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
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

    [When(@"操作者拒絕該授權，原因為「([^」]*)」")]
    public Task WhenRejecting(string reason)
        => PostToGrantAsync("reject", new AccessGrantWorkflowEndpoints.ReasonRequest(reason));

    [When(@"操作者申請將該授權的 scope 改為 ""([^""]*)""")]
    public Task WhenAmending(string scopes)
        => PostToGrantAsync("amend", new AccessGrantWorkflowEndpoints.ScopesRequest(Split(scopes)));

    [Then(@"授權的待審 scope 為 ""([^""]*)""")]
    public async Task ThenPendingScopes(string scopes)
        => (await CurrentGrantAsync()).PendingScopes.Should().Equal(Split(scopes));

    [Given(@"該授權有待審修改 ""([^""]*)""")]
    public async Task GivenPendingAmendment(string scopes)
    {
        var grant = await Db.AccessGrants.SingleAsync(g => g.Id == _ctx.CurrentGrantId);
        Db.Entry(grant).Property(g => g.PendingScopes).CurrentValue = Split(scopes);
        await Db.SaveChangesAsync();
    }

    [When(@"操作者核准該授權的修改")]
    public Task WhenApprovingAmendment() => PostToGrantAsync("approve-amendment");

    [Then(@"授權沒有待審 scope")]
    public async Task ThenNoPendingScopes()
        => (await CurrentGrantAsync()).PendingScopes.Should().BeNull();

    [When(@"操作者拒絕該授權的修改，原因為「([^」]*)」")]
    public Task WhenRejectingAmendment(string reason)
        => PostToGrantAsync("reject-amendment", new AccessGrantWorkflowEndpoints.ReasonRequest(reason));

    [When(@"操作者收回該授權，原因為「([^」]*)」")]
    public Task WhenRevoking(string reason)
        => PostToGrantAsync("revoke", new AccessGrantWorkflowEndpoints.ReasonRequest(reason));

    [Given(@"租戶 ""([^""]*)"" 另有團隊 ""([^""]*)""，Consumer 為 ""([^""]*)""，管理者為 ""([^""]*)""")]
    public async Task GivenAnotherTeam(string tenantId, string name, string consumerId, string admin)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTeam(name, consumerId, admin);
        await Db.SaveChangesAsync();
    }

    [When(@"操作者查詢授權列表")]
    public Task WhenListingGrants() => CaptureAsync(_ctx.Client.GetAsync($"{TenantUrl}/access-grants"));

    [Then(@"授權列表的使用方團隊依序為 ""([^""]*)""")]
    public void ThenListedConsumers(string names)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);
        body.RootElement.GetProperty("data").EnumerateArray()
            .Select(g => g.GetProperty("consumerTeamName").GetString())
            .Should().Equal(Split(names));
    }

    [Then(@"操作者查詢 ""([^""]*)"" 的授權被拒絕，回應為 403 FORBIDDEN")]
    public async Task ThenGrantIsHidden(string consumer)
    {
        var team = await TeamNamedAsync(consumer);
        var grant = await Db.AccessGrants.AsNoTracking().SingleAsync(g => g.ConsumerTeamId == team.Id);
        await CaptureAsync(_ctx.Client.GetAsync($"{TenantUrl}/access-grants/{grant.Id}"));

        ProblemAssertions.RequireProblem(
            _ctx.Response!, _ctx.ResponseBody!, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Then(@"授權狀態為 (Requested|Active|Rejected|Revoked)，裁決原因為「([^」]*)」")]
    public async Task ThenGrantDecision(AccessGrantStatus status, string reason)
    {
        _ctx.Response!.IsSuccessStatusCode.Should().BeTrue(_ctx.ResponseBody);
        var grant = await CurrentGrantAsync();
        grant.Status.Should().Be(status);
        grant.DecisionReason.Should().Be(reason);
    }

    [Then(@"團隊 ""([^""]*)"" 的管理者 ""([^""]*)"" 可以再次向 ""([^""]*)"" 申請 scope ""([^""]*)""")]
    public async Task ThenCanRequestAgain(string consumer, string admin, string provider, string scope)
    {
        var consumerTeam = await TeamNamedAsync(consumer);
        _ctx.AuthenticateAs(TestTokenFactory.CreateConsumerToken(
            sub: admin, tenantId: _ctx.CurrentTenantId, consumerId: consumerTeam.ConsumerId));
        await WhenRequestingAccess(consumer, provider, scope);

        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.Created, _ctx.ResponseBody);
    }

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
