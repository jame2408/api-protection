using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using ApiKeyManagement.TestInfrastructure;

using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using AccessPolicyEntity = ApiKeyManagement.AccessPolicy.Domain.AccessPolicy;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class AccessPolicySteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private CreatePolicyResult? _createResult;
    private RateLimitBody? _requestedRateLimit;

    private sealed record RateLimitBody(int QuotaLimit, string QuotaPeriod, int RateLimit, int BurstLimit);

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
        _ctx.AddSeedTenant("tenant-A");
        _ctx.AddSeedConsumer("consumer-1", "tenant-A");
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

    [Given(@"金鑰 ""(.*)"" 的 AccessPolicy 存在")]
    public async Task GivenKeyHasPolicy(string keyAlias)
    {
        _ctx.CurrentTenantId = "tenant-A";
        _ctx.AddSeedKey(keyAlias);
        await Db.SaveChangesAsync();
    }

    [Given(@"金鑰 ""(.*)"" 的 AccessPolicy 存在，ipAllowlist 為 \[(.*)\]")]
    public async Task GivenKeyHasPolicyWithAllowlist(string keyAlias, string entries)
    {
        await GivenKeyHasPolicy(keyAlias);

        var policy = await Db.AccessPolicies.SingleAsync(p => p.KeyId == _ctx.SeededKeys[keyAlias]);
        Db.Entry(policy).Property(p => p.IpAllowlist).CurrentValue = ParseList(entries);
        await Db.SaveChangesAsync();
    }

    [Given(@"金鑰 ""(.*)"" 沒有關聯的 AccessPolicy")]
    public async Task GivenKeyHasNoPolicy(string keyAlias)
    {
        _ctx.CurrentTenantId = "tenant-A";
        _ctx.AddSeedKey(keyAlias, withPolicy: false);
        await Db.SaveChangesAsync();
    }

    // 覆寫前一個 Given 已 seed 的金鑰狀態，不重新 seed（否則會丟掉它的 policy）。
    [Given(@"""(.*)"" 狀態為 (Active|Expired|Revoked)(?:（非終態）)?")]
    public async Task GivenKeyStatusIs(string keyAlias, ApiKeyStatus status)
    {
        var key = await Db.ApiKeys.SingleAsync(k => k.Id == _ctx.SeededKeys[keyAlias]);
        Db.Entry(key).Property(k => k.Status).CurrentValue = status;
        await Db.SaveChangesAsync();
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"系統在 CreateApiKey 交易內為 ""(.*)"" 建立 Policy")]
    public async Task WhenPolicyIsCreatedWithKey(string keyAlias)
    {
        _ctx.AuthenticateAs(TestTokenFactory.CreateTenantAdminToken(tenantId: _ctx.CurrentTenantId));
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

    [When(@"Consumer 將 ""(.*)"" 的 IP 白名單更新為 \[(.*)\]")]
    public Task WhenConsumerUpdatesAllowlist(string keyAlias, string entries)
        => PutPolicyAsync(keyAlias, "ip-allowlist", new { ipAllowlist = ParseList(entries) });

    [When(@"Consumer 將 ""(.*)"" 的 IP 白名單更新為空集合")]
    public Task WhenConsumerClearsAllowlist(string keyAlias)
        => PutPolicyAsync(keyAlias, "ip-allowlist", new { ipAllowlist = Array.Empty<string>() });

    [When(@"Consumer 嘗試更新 ""(.*)"" 的 IP 白名單")]
    public Task WhenConsumerTriesToUpdateAllowlist(string keyAlias)
        => PutPolicyAsync(keyAlias, "ip-allowlist", new { ipAllowlist = ParseList("\"192.168.1.0/24\"") });

    // 本步驟不帶 alias：沿用 Given seed 的唯一金鑰。
    [When(@"Consumer 將 IP 白名單更新為 \[(.*)\]")]
    public Task WhenConsumerUpdatesSeededAllowlist(string entries)
        => WhenConsumerUpdatesAllowlist(_ctx.SeededKeys.Keys.Single(), entries);

    [When(@"Consumer 更新 ""(.*)"" 的速率限制：quotaLimit (.*), quotaPeriod (.*), rateLimit (.*), burstLimit (.*)")]
    public Task WhenConsumerUpdatesRateLimit(
        string keyAlias, int quotaLimit, string period, int rateLimit, int burstLimit)
    {
        _requestedRateLimit = new(quotaLimit, IsoPeriod(period), rateLimit, burstLimit);
        return PutPolicyAsync(keyAlias, "rate-limit", _requestedRateLimit);
    }

    // 本場景只在乎失敗原因，payload 取合法值。
    [When(@"Consumer 嘗試更新 ""(.*)"" 的速率限制")]
    public Task WhenConsumerTriesToUpdateRateLimit(string keyAlias)
        => PutPolicyAsync(keyAlias, "rate-limit", ValidRateLimit);

    private static readonly RateLimitBody ValidRateLimit = new(50000, "PT1H", 200, 300);

    [When(@"Consumer 更新速率限制：quotaLimit (-?\d+)")]
    public Task WhenConsumerUpdatesQuotaLimit(int quotaLimit)
        => PutRateLimitForNewKeyAsync(ValidRateLimit with { QuotaLimit = quotaLimit });

    // 驗證類場景沒有 Given：自行 seed 一把有 policy 的 Active 金鑰。
    private async Task PutRateLimitForNewKeyAsync(RateLimitBody body)
    {
        await GivenKeyHasPolicy("key-A");
        await PutPolicyAsync("key-A", "rate-limit", body);
    }

    [When(@"Consumer 更新速率限制：rateLimit (-?\d+)")]
    public Task WhenConsumerUpdatesRateOnly(int rateLimit)
        => PutRateLimitForNewKeyAsync(ValidRateLimit with { RateLimit = rateLimit });

    [When(@"Consumer 更新速率限制：rateLimit (-?\d+), burstLimit (-?\d+)")]
    public Task WhenConsumerUpdatesRateAndBurst(int rateLimit, int burstLimit)
        => PutRateLimitForNewKeyAsync(ValidRateLimit with { RateLimit = rateLimit, BurstLimit = burstLimit });

    [When(@"Consumer 更新速率限制：quotaPeriod (.*)")]
    public Task WhenConsumerUpdatesQuotaPeriod(string period)
        => PutRateLimitForNewKeyAsync(ValidRateLimit with { QuotaPeriod = IsoPeriod(period) });

    // Gherkin 的可讀寫法 → wire 的 ISO 8601。
    private static string IsoPeriod(string text) => text switch
    {
        "1hour" => "PT1H",
        "5min" => "PT5M",
        _ => text,
    };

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

    [Then(@"AccessPolicy 的 ipAllowlist 更新為 \[(.*)\]")]
    public async Task ThenAllowlistIs(string entries)
    {
        var expected = ParseList(entries);
        var policy = await SeededPolicyAsync();

        policy.IpAllowlist.Should().Equal(expected);

        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        doc.RootElement.GetProperty("policyId").GetGuid().Should().Be(policy.Id);
        doc.RootElement.GetProperty("keyId").GetGuid().Should().Be(policy.KeyId);
        Strings(doc.RootElement.GetProperty("ipAllowlist")).Should().Equal(expected);
    }

    [Then(@"系統產生 PolicyUpdated 事件，changedFields 包含 ""ipAllowlist""，含 before 和 after")]
    public async Task ThenAllowlistUpdateIsPublished()
    {
        var policy = await SeededPolicyAsync();
        using var payload = Db.RequireOutboxEvent("PolicyUpdated", policy.Id);
        var root = payload.RootElement;

        root.GetProperty("policyId").GetGuid().Should().Be(policy.Id);
        root.GetProperty("keyId").GetGuid().Should().Be(policy.KeyId);
        Strings(root.GetProperty("changedFields")).Should().Equal("ipAllowlist");
        // before／after 只含變更欄位（integration spec §6.2）。
        root.GetProperty("before").EnumerateObject().Select(p => p.Name).Should().Equal("ipAllowlist");
        root.GetProperty("after").EnumerateObject().Select(p => p.Name).Should().Equal("ipAllowlist");
        Strings(root.GetProperty("before").GetProperty("ipAllowlist")).Should().BeEmpty();
        Strings(root.GetProperty("after").GetProperty("ipAllowlist")).Should().Equal(policy.IpAllowlist);
    }

    [Then(@"AccessPolicy 的 ipAllowlist 更新為空集合（不限制 IP）")]
    public async Task ThenAllowlistIsEmpty()
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);
        (await SeededPolicyAsync()).IpAllowlist.Should().BeEmpty();
    }

    [Then(@"系統產生 PolicyUpdated 事件")]
    public async Task ThenPolicyUpdatedIsPublished()
    {
        var policy = await SeededPolicyAsync();
        using var payload = Db.RequireOutboxEvent("PolicyUpdated", policy.Id);
        Strings(payload.RootElement.GetProperty("changedFields")).Should().Equal("ipAllowlist");
    }

    [Then(@"更新失敗，錯誤原因為「(.*)」")]
    public void ThenUpdateFails(string reason)
    {
        // api-spec.md §3.3 錯誤碼 wire contract — 刻意重述字面值。
        var map = new Dictionary<string, (HttpStatusCode Status, string ErrorCode)>
        {
            ["Policy 不存在"] = (HttpStatusCode.NotFound, "NOT_FOUND"),
            ["規則不存在"] = (HttpStatusCode.NotFound, "NOT_FOUND"),
            ["至少須提供一個更新欄位"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:no_update_fields"),
            ["condition 結構不合法"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:condition_invalid"),
            ["Consumer 不存在"] = (HttpStatusCode.NotFound, "NOT_FOUND"),
            ["Consumer 名稱在此租戶內已存在"] = (HttpStatusCode.Conflict, "CONSUMER_NAME_DUPLICATE"),
            // api-spec.md §3.1.8：不屬於該租戶與不存在回同一個 404，不洩漏他租戶資料是否存在。
            ["Consumer 不屬於該租戶"] = (HttpStatusCode.NotFound, "NOT_FOUND"),
            ["金鑰已在終態，無法修改 Policy"] = (HttpStatusCode.Conflict, "KEY_IN_TERMINAL_STATE"),
            ["CIDR 格式不合法"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:cidr_invalid"),
            ["禁止使用 0.0.0.0/0，如需不限制請使用空集合"] =
                (HttpStatusCode.UnprocessableEntity, "WILDCARD_CIDR_FORBIDDEN"),
            ["quotaLimit 必須大於 0"] =
                (HttpStatusCode.BadRequest, "VALIDATION_ERROR:quota_limit_not_positive"),
            ["rateLimit 必須大於 0"] =
                (HttpStatusCode.BadRequest, "VALIDATION_ERROR:rate_limit_not_positive"),
            ["burstLimit 必須大於或等於 rateLimit"] =
                (HttpStatusCode.UnprocessableEntity, "BURST_LIMIT_INVALID"),
            ["quotaPeriod 必須為 1min、1hour、1day 或 1month"] =
                (HttpStatusCode.BadRequest, "VALIDATION_ERROR:quota_period_invalid"),
        };
        var (status, errorCode) = map[reason];

        ProblemAssertions.RequireProblem(_ctx.Response!, _ctx.ResponseBody!, status, errorCode);
    }

    [Then(@"AccessPolicy 的 rateLimitConfig 更新為指定值")]
    public async Task ThenRateLimitIsUpdated()
    {
        var policy = await SeededPolicyAsync();
        policy.RateLimitConfig.Should().BeEquivalentTo(_requestedRateLimit);

        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        doc.RootElement.GetProperty("policyId").GetGuid().Should().Be(policy.Id);
        doc.RootElement.GetProperty("keyId").GetGuid().Should().Be(policy.KeyId);
        ReadRateLimit(doc.RootElement.GetProperty("rateLimitConfig")).Should().Be(_requestedRateLimit);
    }

    [Then(@"系統產生 PolicyUpdated 事件，changedFields 包含 ""rateLimitConfig""，含 before 和 after")]
    public async Task ThenRateLimitUpdateIsPublished()
    {
        var policy = await SeededPolicyAsync();
        using var payload = Db.RequireOutboxEvent("PolicyUpdated", policy.Id);
        var root = payload.RootElement;

        root.GetProperty("policyId").GetGuid().Should().Be(policy.Id);
        root.GetProperty("keyId").GetGuid().Should().Be(policy.KeyId);
        Strings(root.GetProperty("changedFields")).Should().Equal("rateLimitConfig");
        root.GetProperty("before").EnumerateObject().Select(p => p.Name).Should().Equal("rateLimitConfig");
        root.GetProperty("after").EnumerateObject().Select(p => p.Name).Should().Equal("rateLimitConfig");
        RequireSystemDefaultRateLimit(root.GetProperty("before").GetProperty("rateLimitConfig"));
        ReadRateLimit(root.GetProperty("after").GetProperty("rateLimitConfig"))
            .Should().Be(_requestedRateLimit);
    }

    private static RateLimitBody ReadRateLimit(JsonElement config) => new(
        config.GetProperty("quotaLimit").GetInt32(),
        config.GetProperty("quotaPeriod").GetString()!,
        config.GetProperty("rateLimit").GetInt32(),
        config.GetProperty("burstLimit").GetInt32());

    private Task<AccessPolicyEntity> SeededPolicyAsync()
    {
        var keyId = _ctx.SeededKeys.Values.Single();
        return Db.AccessPolicies.AsNoTracking().SingleAsync(p => p.KeyId == keyId);
    }

    // Consumer 操作自身金鑰（seed 的金鑰屬於 "any-consumer"）。
    private async Task PutPolicyAsync(string keyAlias, string resource, object body)
    {
        _ctx.AuthenticateAs(TestTokenFactory.CreateConsumerToken(
            tenantId: _ctx.CurrentTenantId, consumerId: "any-consumer"));
        _ctx.Response = await _ctx.Client.PutAsJsonAsync(
            $"/api/v1/tenants/{_ctx.CurrentTenantId}/keys/{_ctx.SeededKeys[keyAlias]}/policy/{resource}",
            body);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    // Gherkin 的 ["a", "b"] 內容本身即 JSON 陣列元素。
    private static string[] ParseList(string entries)
        => JsonSerializer.Deserialize<string[]>($"[{entries}]")!;

    private static IEnumerable<string?> Strings(JsonElement array)
        => array.EnumerateArray().Select(e => e.GetString());

    // api-spec.md §3.3.1 系統預設限流值（以字面值鎖定，不引用 production 常數）。
    private static void RequireSystemDefaultRateLimit(JsonElement config)
    {
        config.GetProperty("quotaLimit").GetInt32().Should().Be(10000);
        config.GetProperty("quotaPeriod").GetString().Should().Be("PT1H");
        config.GetProperty("rateLimit").GetInt32().Should().Be(100);
        config.GetProperty("burstLimit").GetInt32().Should().Be(150);
    }
}
