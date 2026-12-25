using System.Net;
using System.Net.Http.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.KeyLifecycle.RevokeLeakedKeys;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>Actors and rejection assertions of 21_Authorization.feature (ADR-033 §2).</summary>
[Binding]
public class AuthorizationSteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    [Given(@"操作者為租戶 ""([^""]*)"" 的 TenantAdmin")]
    public void GivenTenantAdminOf(string tenantId)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateTenantAdminToken(tenantId: tenantId));

    [Given(@"操作者為租戶 ""([^""]*)"" 的 Consumer ""([^""]*)""")]
    public void GivenConsumerOf(string tenantId, string consumerId)
        => _ctx.AuthenticateAs(TestTokenFactory.CreateConsumerToken(tenantId: tenantId, consumerId: consumerId));

    [Given(@"操作者為 Platform Admin")]
    public void GivenPlatformAdmin()
        => _ctx.AuthenticateAs(TestTokenFactory.CreatePlatformAdminToken());

    [Given(@"操作者為缺少 tenantId claim 的 TenantAdmin")]
    public void GivenTenantAdminWithoutTenantClaim()
        => _ctx.AuthenticateAs(TestTokenFactory.CreateTenantAdminToken(tenantId: null));

    [Given(@"操作者為缺少 consumerId claim 的 Consumer")]
    public void GivenConsumerWithoutConsumerClaim()
        => _ctx.AuthenticateAs(TestTokenFactory.CreateConsumerToken(
            tenantId: _ctx.CurrentTenantId, consumerId: null));

    [Given(@"操作者未帶 token")]
    public void GivenAnonymousCaller()
        => _ctx.Client.DefaultRequestHeaders.Authorization = null;

    [When(@"操作者在 Consumer ""([^""]*)"" 路徑下建立金鑰")]
    public async Task WhenCreatingKeyUnderConsumer(string consumerId)
    {
        // 請求本身合法（scope 已註冊），拒絕只能來自授權。
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            $"/api/v1/tenants/{_ctx.CurrentTenantId}/consumers/{consumerId}/keys",
            new CreateApiKeyEndpoint.Request(
                "authz-key", "Production", ["orders:read"], DateTimeOffset.UtcNow.AddDays(30)));
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    [When(@"操作者將 ""([^""]*)"" 的 IP 白名單更新為 \[""([^""]*)""\]")]
    public async Task WhenCurrentActorUpdatesAllowlist(string keyAlias, string cidr)
    {
        _ctx.Response = await _ctx.Client.PutAsJsonAsync(
            $"/api/v1/tenants/{_ctx.CurrentTenantId}/keys/{_ctx.SeededKeys[keyAlias]}/policy/ip-allowlist",
            new { ipAllowlist = new[] { cidr } });
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    [When(@"呼叫者回報 prefix ""([^""]*)"" 外洩")]
    public async Task WhenCallerReportsLeak(string prefix)
    {
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            RevokeLeakedKeysEndpoint.Route, new RevokeLeakedKeysEndpoint.Request(prefix));
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    [Then(@"呼叫被拒絕，回應為 401 UNAUTHORIZED")]
    public void ThenCallIsUnauthorized()
        => ProblemAssertions.RequireProblem(
            _ctx.Response!, _ctx.ResponseBody!, HttpStatusCode.Unauthorized, "UNAUTHORIZED");

    [Then(@"""([^""]*)"" 的狀態仍為 Active")]
    public async Task ThenKeyIsStillActive(string keyAlias)
    {
        var keyId = _ctx.SeededKeys[keyAlias];
        var key = await Db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId);

        key.Status.Should().Be(ApiKeyStatus.Active);
    }

    [Then(@"""([^""]*)"" 沒有任何金鑰")]
    public async Task ThenConsumerHasNoKeys(string consumerId)
    {
        var count = await Db.ApiKeys.AsNoTracking().CountAsync(k => k.ConsumerId == consumerId);

        count.Should().Be(0);
    }

    [Then(@"""([^""]*)"" 的 AccessPolicy 未被變更")]
    public async Task ThenPolicyIsUnchanged(string keyAlias)
    {
        var keyId = _ctx.SeededKeys[keyAlias];
        var policy = await Db.AccessPolicies.AsNoTracking().SingleAsync(p => p.KeyId == keyId);

        policy.IpAllowlist.Should().BeEmpty();
    }
}
