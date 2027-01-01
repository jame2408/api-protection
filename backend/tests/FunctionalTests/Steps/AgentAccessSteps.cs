using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.FunctionalTests.Signatures;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>Actors, actions and outcomes of 30_AgentAccess.feature (ADR-062).</summary>
[Binding]
public class AgentAccessSteps(FunctionalTestContext ctx)
{
    private static readonly string[] AgentKeyScopes = ["orders:read"];

    private readonly FunctionalTestContext _ctx = ctx;

    [Given(@"操作者為代表租戶 ""([^""]*)"" 的 TenantAdmin 的 AI")]
    public void GivenAgentForTenantAdmin(string tenantId)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateAgentToken(tenantId: tenantId));

    [Given(@"操作者為代表 ""([^""]*)"" 的 AI")]
    public void GivenAgentForPlatformRole(string role)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateAgentToken(role, sub: "platform-1", tenantId: null));

    [Given(@"操作者為以未登記的 client ""([^""]*)"" 取得權杖的 TenantAdmin")]
    public void GivenTenantAdminOnAnUnknownClient(string client)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateTokenWith(
            "TenantAdmin", new Dictionary<string, object> { ["client_id"] = client }));

    [When(@"操作者查詢租戶 ""([^""]*)"" 的金鑰列表")]
    public Task WhenOperatorListsKeys(string tenantId) => GetAsync($"/api/v1/tenants/{tenantId}/keys");

    [When(@"AI 為 ""([^""]*)"" 建立 ""([^""]*)"" 的 ""([^""]*)"" 金鑰")]
    public async Task WhenAgentCreatesKey(string consumerId, string environment, string credentialType)
    {
        using var signer = new TestSigner();

        await PostAsync(
            $"/api/v1/tenants/{_ctx.CurrentTenantId}/consumers/{consumerId}/keys",
            new
            {
                name = "agent-key",
                environment,
                scopes = AgentKeyScopes,
                expiresAt = DateTimeOffset.UtcNow.AddDays(30),
                credentialType = credentialType == "省略" ? null : credentialType,
                publicKey = credentialType == "Signature" ? signer.PublicKeyPem : null,
            });
    }

    [Then(@"稽核紀錄的操作者是 ""([^""]*)""，AI 是 ""([^""]*)""")]
    public async Task ThenAuditNamesBoth(string subject, string agent)
    {
        await RecordAuditEntriesAsync();
        // 稽核不開放給 AI：由本人用自己的工具查。
        _ctx.AuthenticateAs(TestTokenFactory.CreateTokenWith(
            "TenantAdmin",
            new Dictionary<string, object> { ["client_id"] = TestTokenFactory.HumanClient },
            sub: subject, tenantId: _ctx.CurrentTenantId));
        await GetAsync($"/api/v1/tenants/{_ctx.CurrentTenantId}/audit-logs");

        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);
        var actors = body.RootElement.GetProperty("data").EnumerateArray()
            .Select(entry => entry.GetProperty("actor"))
            .ToList();
        actors.Should().NotBeEmpty();
        actors.Should().AllSatisfy(actor =>
        {
            actor.GetProperty("id").GetString().Should().Be(subject);
            actor.GetProperty("agent").GetString().Should().Be(agent);
        });
    }

    [Given(@"租戶 ""([^""]*)"" 有 ""([^""]*)"" 的簽章金鑰 ""([^""]*)""，狀態為 ""([^""]*)""")]
    public async Task GivenSignatureKey(string tenantId, string environment, string keyAlias, string status)
    {
        _ctx.CurrentTenantId = tenantId;
        var db = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ScopeRegistryEntries.Add(new ScopeRegistryEntry("orders:read"));
        using var signer = new TestSigner();
        var key = _ctx.AddSeedSignatureKey(keyAlias, signer, "orders:read", "consumer-1", environment);
        db.Entry(key).Property(k => k.Status).CurrentValue = Enum.Parse<ApiKeyStatus>(status);
        await db.SaveChangesAsync();
    }

    [Given(@"租戶 ""([^""]*)"" 有 Sandbox 的 Bearer 金鑰 ""([^""]*)""")]
    public async Task GivenSandboxBearerKey(string tenantId, string keyAlias)
    {
        _ctx.CurrentTenantId = tenantId;
        var db = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ScopeRegistryEntries.Add(new ScopeRegistryEntry("seed:read"));
        _ctx.AddSeedKey(keyAlias, consumerId: "consumer-1", environment: "Sandbox");
        await db.SaveChangesAsync();
    }

    [When(@"AI (輪替|暫停|恢復|撤銷) ""([^""]*)""")]
    public async Task WhenAgentChangesKey(string action, string keyAlias)
    {
        var url = $"/api/v1/tenants/{_ctx.CurrentTenantId}/keys/{_ctx.SeededKeys[keyAlias]}";
        using var signer = new TestSigner();

        await (action switch
        {
            // Bearer 金鑰的輪替不能帶公鑰；簽章金鑰必須帶。
            "輪替" => PostAsync(
                $"{url}/rotate", new { publicKey = _ctx.SeededRawKeys.ContainsKey(keyAlias) ? null : signer.PublicKeyPem }),
            "暫停" => PostAsync($"{url}/suspend", new { reason = "agent" }),
            "恢復" => PostAsync($"{url}/resume", new { }),
            _ => PostAsync($"{url}/revoke", new { reason = "agent" }),
        });
    }

    [Then(@"""([^""]*)"" 目前的狀態為 ""([^""]*)""")]
    public async Task ThenKeyHasStatus(string keyAlias, string status)
    {
        var db = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var keyId = _ctx.SeededKeys[keyAlias];
        var key = await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId);

        key.Status.ToString().Should().Be(status, _ctx.ResponseBody);
    }

    [Then(@"沒有建立金鑰，也沒有留下其他資料")]
    public async Task ThenNothingIsStored()
    {
        var db = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

        (await db.ApiKeys.CountAsync()).Should().Be(0);
        (await db.AccessPolicies.CountAsync()).Should().Be(0);
        // 前置步驟直接寫資料，不發事件；outbox 有東西就是這次請求留下的。
        (await db.OutboxMessages.CountAsync()).Should().Be(0);
    }

    // 稽核由事件訂閱寫入；測試主機不跑背景工作，直接把 outbox 的事件交給稽核。
    private async Task RecordAuditEntriesAsync()
    {
        var db = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();
        var messages = await db.OutboxMessages.AsNoTracking().OrderBy(m => m.Sequence).ToListAsync();
        foreach (var message in messages)
        {
            var recorded = await _ctx.InScopedHandlerAsync<IRecordAuditEntryHandler,
                Result<RecordAuditEntryResponse, Failure>>(h => h.HandleAsync(OutboxRelay.ToEnvelope(message)));
            recorded.IsSuccess.Should().BeTrue(message.EventType);
        }
    }

    [When(@"AI 查詢 Scope 清單")]
    public Task WhenAgentListsScopes() => GetAsync("/api/v1/scopes");

    [When(@"AI 查詢租戶 ""([^""]*)"" 的金鑰列表")]
    public Task WhenAgentListsKeys(string tenantId) => GetAsync($"/api/v1/tenants/{tenantId}/keys");

    [When(@"AI 查詢租戶 ""([^""]*)"" 的稽核紀錄")]
    public Task WhenAgentSearchesAuditLogs(string tenantId) => GetAsync($"/api/v1/tenants/{tenantId}/audit-logs");

    [Given(@"AI 已用完自己的呼叫額度")]
    public async Task GivenAgentHasUsedItsAllowance()
    {
        // 預設每分鐘 60 次；迴圈本身花的時間會補回少許。
        var status = HttpStatusCode.OK;
        for (var i = 0; i < 70 && status == HttpStatusCode.OK; i++)
        {
            using var response = await _ctx.Client.GetAsync("/api/v1/scopes");
            status = response.StatusCode;
        }

        status.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Then(@"本人用自己的工具查詢 Scope 清單仍成功")]
    public async Task ThenTheUserIsNotLimited()
    {
        _ctx.AuthenticateAs(TestTokenFactory.CreateTokenWith(
            "TenantAdmin",
            new Dictionary<string, object> { ["client_id"] = TestTokenFactory.HumanClient },
            sub: "tenant-admin-1", tenantId: "tenant-A"));
        await GetAsync("/api/v1/scopes");

        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
    }

    [Given(@"安全管理員已強制登出本人")]
    public async Task GivenTheUserIsSignedOut()
    {
        var agentToken = _ctx.AuthToken;
        _ctx.AuthenticateAs(TestTokenFactory.CreateTokenWith(
            "SecurityAdmin",
            new Dictionary<string, object> { ["client_id"] = TestTokenFactory.HumanClient },
            sub: "security-admin-1", tenantId: null));
        await PostAsync("/api/v1/admin/users/sign-out", new { subject = "tenant-admin-1", reason = "stolen laptop" });
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        _ctx.AuthenticateAs(agentToken);
    }

    [Then(@"查詢成功，列表包含 ""([^""]*)""")]
    public void ThenListContains(string keyAlias)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        using var body = JsonDocument.Parse(_ctx.ResponseBody!);

        body.RootElement.GetProperty("data").EnumerateArray()
            .Select(key => key.GetProperty("keyId").GetGuid())
            .Should().Contain(_ctx.SeededKeys[keyAlias]);
    }

    private async Task PostAsync(string url, object body)
    {
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(url, body);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private async Task GetAsync(string url)
    {
        _ctx.Response = await _ctx.Client.GetAsync(url);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }
}
