using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TenantManagement.Domain;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class AccessPolicySteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private CreatePolicyResult? _createResult;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    // 金鑰尚不存在（由 When 經 CreateApiKey 建立），這裡只備妥通過 CreateApiKey guard 的前置資料。
    [Given(@"金鑰 ""(.*)"" 尚未關聯任何 AccessPolicy")]
    public async Task GivenKeyHasNoPolicyYet(string keyAlias)
    {
        _ctx.CurrentTenantId = "tenant-A";
        Db.Tenants.Add(new Tenant("tenant-A", TenantStatus.Active));
        Db.Consumers.Add(new Consumer("consumer-1", "tenant-A"));
        Db.ScopeRegistryEntries.Add(new ScopeRegistryEntry("any:read"));
        await Db.SaveChangesAsync();
    }

    [Given(@"金鑰 ""(.*)"" 已關聯一個 AccessPolicy")]
    public async Task GivenKeyAlreadyHasPolicy(string keyAlias)
    {
        _ctx.CurrentTenantId = "tenant-A";
        _ctx.AddSeedKey(keyAlias);
        await Db.SaveChangesAsync();
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"系統在 CreateApiKey 交易內為 ""(.*)"" 建立 Policy")]
    public async Task WhenPolicyIsCreatedWithKey(string keyAlias)
    {
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            $"/api/v1/tenants/{_ctx.CurrentTenantId}/consumers/consumer-1/keys",
            new CreateApiKeyEndpoint.Request(
                Name: keyAlias,
                Environment: "Production",
                Scopes: ["any:read"],
                ExpiresAt: DateTimeOffset.UtcNow.AddDays(30)));
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
        _ctx.Response.StatusCode.Should().Be(HttpStatusCode.Created);

        using var doc = JsonDocument.Parse(_ctx.ResponseBody);
        _ctx.SeededKeys[keyAlias] = doc.RootElement.GetProperty("keyId").GetGuid();
    }

    // 重複建立沒有對外端點：直接呼叫跨 BC contract（I2 的實際觸發面）。
    [When(@"系統嘗試為 ""(.*)"" 再次建立 Policy")]
    public async Task WhenPolicyIsCreatedAgain(string keyAlias)
    {
        _createResult = await _ctx.InScopedHandlerAsync<IAccessPolicyService, CreatePolicyResult>(
            service => service.CreateDefaultPolicyAsync(_ctx.SeededKeys[keyAlias], _ctx.CurrentTenantId));
    }

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"產生新的 AccessPolicy，ipAllowlist 為空集合，rateLimitConfig 為系統預設值")]
    public async Task ThenDefaultPolicyIsCreated()
    {
        var keyId = _ctx.SeededKeys.Values.Single();
        var policy = await Db.AccessPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.KeyId == keyId);

        policy.Should().NotBeNull("the new policy must point at the key it was created for");
        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        policy!.Id.Should().Be(doc.RootElement.GetProperty("policyId").GetGuid());
        policy.IpAllowlist.Should().BeEmpty();
        policy.RateLimitConfig.Should().BeEquivalentTo(
            new { QuotaLimit = 10000, QuotaPeriod = "PT1H", RateLimit = 100, BurstLimit = 150 });
    }

    [Then(@"系統產生 PolicyCreated 事件，包含 policyId、keyId、ipAllowlist、rateLimitConfig")]
    public void ThenPolicyCreatedIsPublished()
    {
        var keyId = _ctx.SeededKeys.Values.Single();
        var policyId = Db.AccessPolicies.AsNoTracking().Single(p => p.KeyId == keyId).Id;

        using var payload = Db.RequireOutboxEvent("PolicyCreated", policyId);
        var root = payload.RootElement;
        root.GetProperty("policyId").GetGuid().Should().Be(policyId);
        root.GetProperty("keyId").GetGuid().Should().Be(keyId);
        root.GetProperty("ipAllowlist").GetArrayLength().Should().Be(0);
        RequireSystemDefaultRateLimit(root.GetProperty("rateLimitConfig"));
    }

    // Scope 讓本 binding 優先於 CreateApiKeySteps 的泛型「建立失敗，…」（該者斷言 HTTP 回應）。
    [Scope(Feature = "建立 Access Policy")]
    [Then(@"建立失敗，錯誤原因為「該金鑰已有關聯的 AccessPolicy」")]
    public void ThenDuplicatePolicyIsRejected()
    {
        _createResult!.ErrorCode.Should().Be("POLICY_ALREADY_EXISTS");
        _createResult.PolicyId.Should().BeNull();
    }

    // api-spec.md §3.3.1 系統預設限流值（以字面值鎖定，不引用 production 常數）。
    private static void RequireSystemDefaultRateLimit(JsonElement config)
    {
        config.GetProperty("quotaLimit").GetInt32().Should().Be(10000);
        config.GetProperty("quotaPeriod").GetString().Should().Be("PT1H");
        config.GetProperty("rateLimit").GetInt32().Should().Be(100);
        config.GetProperty("burstLimit").GetInt32().Should().Be(150);
    }
}
