using System.Net;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>Actors, actions and outcomes of 30_AgentAccess.feature (ADR-062).</summary>
[Binding]
public class AgentAccessSteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    [Given(@"操作者為代表租戶 ""([^""]*)"" 的 TenantAdmin 的 AI")]
    public void GivenAgentForTenantAdmin(string tenantId)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateAgentToken(tenantId: tenantId));

    [Given(@"操作者為代表 ""([^""]*)"" 的 AI")]
    public void GivenAgentForPlatformRole(string role)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateAgentToken(role, sub: "platform-1", tenantId: null));

    [When(@"AI 查詢 Scope 清單")]
    public Task WhenAgentListsScopes() => GetAsync("/api/v1/scopes");

    [When(@"AI 查詢租戶 ""([^""]*)"" 的金鑰列表")]
    public Task WhenAgentListsKeys(string tenantId) => GetAsync($"/api/v1/tenants/{tenantId}/keys");

    [When(@"AI 查詢租戶 ""([^""]*)"" 的稽核紀錄")]
    public Task WhenAgentSearchesAuditLogs(string tenantId) => GetAsync($"/api/v1/tenants/{tenantId}/audit-logs");

    [Then(@"查詢成功，列表包含 ""([^""]*)""")]
    public void ThenListContains(string keyAlias)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);

        body.RootElement.GetProperty("data").EnumerateArray()
            .Select(key => key.GetProperty("keyId").GetGuid())
            .Should().Contain(_ctx.SeededKeys[keyAlias]);
    }

    private async Task GetAsync(string url)
    {
        _ctx.Response = await _ctx.Client.GetAsync(url);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }
}
