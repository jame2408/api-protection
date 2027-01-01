using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.CreateApiKey;
using ApiKeyManagement.TestInfrastructure;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TenantManagement.Domain;

using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class CreateApiKeySteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters =
        {
            new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false),
        },
    };

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private IApiKeyHasher Hasher =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<IApiKeyHasher>();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"租戶 ""(.*)"" 狀態為 Active")]
    public async Task GivenTenantIsActive(string tenantId)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId);
        await Db.SaveChangesAsync();
    }

    [Given(@"租戶 ""(.*)"" 不存在")]
    public void GivenTenantDoesNotExist(string tenantId)
    {
        _ctx.CurrentTenantId = tenantId;
        // no-op: tenant is absent from DB by default
    }

    [Given(@"租戶 ""(.*)"" 狀態為 Suspended")]
    public async Task GivenTenantIsSuspended(string tenantId)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId, TenantStatus.Suspended);
        await Db.SaveChangesAsync();
    }

    [Given(@"Consumer ""(.*)"" 屬於 ""(.*)""")]
    public async Task GivenConsumerBelongsToTenant(string consumerId, string tenantId)
    {
        _ctx.AddSeedConsumer(consumerId, tenantId);
        await Db.SaveChangesAsync();
    }

    [Given(@"Consumer ""(.*)"" 不屬於 ""(.*)""")]
    public async Task GivenConsumerDoesNotBelongToTenant(string consumerId, string tenantId)
    {
        _ctx.CurrentTenantId = tenantId;
        // 租戶可能已由前一個 Given 建好（13_ValidateConsumer）：沿用，不重複 seed。
        if (!await Db.Tenants.AnyAsync(t => t.Id == tenantId))
        {
            _ctx.AddSeedTenant(tenantId);
        }

        // Consumer exists but belongs to a different tenant — this scenario must test
        // cross-tenant isolation, not mere absence of the consumer row.
        _ctx.AddSeedConsumer(consumerId, "tenant-OTHER");
        await Db.SaveChangesAsync();
    }

    [Given(@"""(.*)"" 在 Production 環境的 Active 金鑰數為 (\d+)，上限為 (\d+)")]
    public async Task GivenActiveKeyCount(string consumerId, int current, int limit)
    {
        await SeedDefaultPreconditionsIfMissingAsync(consumerId);

        // Seed `current` Active keys for this consumer in Production
        for (var i = 0; i < current; i++)
        {
            var (key, _) = ApiKey.Create(
                consumerId: consumerId,
                tenantId: _ctx.CurrentTenantId,
                name: $"seed-key-{i}",
                environment: "Production",
                scopes: ["seed:read"],
                expiresAt: DateTimeOffset.UtcNow.AddDays(30),
                policyId: Guid.NewGuid(),
                hasher: Hasher);

            Db.ApiKeys.Add(key);
        }

        await Db.SaveChangesAsync();
    }

    [Given(@"""(.*)"" 在 Production 環境沒有名為 ""(.*)"" 的金鑰")]
    public static void GivenKeyNameNotExists(string consumerId, string keyName)
    {
        // no-op: key absent from DB by default
    }

    [Given(@"""(.*)"" 在 Production 環境已有名為 ""(.*)"" 的金鑰")]
    public async Task GivenKeyNameAlreadyExists(string consumerId, string keyName)
    {
        await SeedDefaultPreconditionsIfMissingAsync(consumerId);

        var (key, _) = ApiKey.Create(
            consumerId: consumerId,
            tenantId: _ctx.CurrentTenantId,
            name: keyName,
            environment: "Production",
            scopes: ["seed:read"],
            expiresAt: DateTimeOffset.UtcNow.AddDays(30),
            policyId: Guid.NewGuid(),
            hasher: Hasher);

        Db.ApiKeys.Add(key);
        await Db.SaveChangesAsync();
    }

    [Given(@"Scopes ""(.*)"", ""(.*)"" 已在 Scope Registry 註冊")]
    public async Task GivenScopesRegistered(string scope1, string scope2)
    {
        Db.ScopeRegistryEntries.AddRange(
            new ScopeRegistryEntry(scope1),
            new ScopeRegistryEntry(scope2));
        await Db.SaveChangesAsync();
    }

    [Given(@"Scope ""(.*)"" 未在 Scope Registry 註冊")]
    public static void GivenScopeNotRegistered(string scope)
    {
        // no-op: scope absent from DB by default
    }

    [Given(@"指定到期時間為 (\d+) 天後，未超過最大允許有效期")]
    public void GivenExpiresInDays(int days)
    {
        _ctx.ExpiresInDays = days;
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"""(.*)"" 在 Production 環境建立金鑰，名稱 ""(.*)""，scopes \[""(.*)"", ""(.*)""\]，到期 (\d+) 天後")]
    public async Task WhenCreateApiKey(string consumerId, string keyName, string scope1, string scope2,
        int expiresInDays)
    {
        await PostCreateKeyAsync(consumerId, name: keyName, scopes: [scope1, scope2],
            expiresAt: _ctx.ServiceScope!.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow()
                .AddDays(expiresInDays));
    }

    [When(@"Consumer 嘗試在 ""(.*)"" 下建立金鑰")]
    public async Task WhenConsumerTriesToCreateKeyUnderTenant(string tenantId)
    {
        await PostCreateKeyAsync(tenantId: tenantId);
    }

    [When(@"""(.*)"" 嘗試在 ""(.*)"" 下建立金鑰")]
    public async Task WhenSpecificConsumerTriesToCreateKey(string consumerId, string tenantId)
    {
        await PostCreateKeyAsync(consumerId, tenantId: tenantId);
    }

    [When(@"""(.*)"" 在 Production 環境建立新金鑰")]
    public async Task WhenConsumerCreatesNewKey(string consumerId)
    {
        await PostCreateKeyAsync(consumerId, name: "new-key");
    }

    [When(@"""(.*)"" 在 Production 環境建立名為 ""(.*)"" 的金鑰")]
    public async Task WhenConsumerCreatesKeyWithName(string consumerId, string keyName)
    {
        await PostCreateKeyAsync(consumerId, name: keyName);
    }

    // Seed default preconditions (tenant, consumer, default scope "any:read") for scenarios
    // whose only Given describes an absence (e.g. unregistered scope) and thus reach the
    // When step with no tenant/consumer/scope seeded; this lets the request pass every guard
    // ahead of the guard under test.
    private async Task SeedDefaultPreconditionsIfMissingAsync(string consumerId)
    {
        if (!string.IsNullOrEmpty(_ctx.CurrentTenantId))
            return;

        _ctx.CurrentTenantId = "tenant-A";
        _ctx.AddSeedTenant("tenant-A");
        _ctx.AddSeedConsumer(consumerId, "tenant-A");
        Db.ScopeRegistryEntries.Add(new ScopeRegistryEntry("any:read"));
        await Db.SaveChangesAsync();
    }

    private async Task PostCreateKeyAsync(
        string consumerId = "any-consumer",
        string? tenantId = null,
        string name = "any-key",
        string[]? scopes = null,
        DateTimeOffset? expiresAt = null,
        string environment = "Production")
    {
        var request = new CreateApiKeyEndpoint.Request(
            Name: name,
            Environment: environment,
            Scopes: scopes ?? ["any:read"],
            ExpiresAt: expiresAt ?? DateTimeOffset.UtcNow.AddDays(30));

        // 場景措辭是 Consumer 自行建立（api-spec §3.2.1 限自身 consumerId）。
        _ctx.AuthenticateAs(TestTokenFactory.CreateConsumerToken(
            tenantId: tenantId ?? _ctx.CurrentTenantId, consumerId: consumerId));

        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId ?? _ctx.CurrentTenantId}/consumers/{consumerId}/keys",
            request);

        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    [When(@"Consumer 建立金鑰，scopes 包含 ""(.*)""")]
    public async Task WhenConsumerCreatesKeyWithScope(string scope)
    {
        await SeedDefaultPreconditionsIfMissingAsync("any-consumer");
        await PostCreateKeyAsync(scopes: [scope]);
    }

    [When(@"Consumer 建立金鑰，環境為 ""(.*)""")]
    public async Task WhenConsumerCreatesKeyInEnvironment(string environment)
    {
        await SeedDefaultPreconditionsIfMissingAsync("any-consumer");
        await PostCreateKeyAsync(environment: environment);
    }

    [When(@"Consumer 建立金鑰，scopes 為空")]
    public async Task WhenConsumerCreatesKeyWithEmptyScopes()
    {
        await SeedDefaultPreconditionsIfMissingAsync("any-consumer");
        await PostCreateKeyAsync(scopes: []);
    }

    [When(@"Consumer 建立金鑰，到期時間為昨天")]
    public async Task WhenConsumerCreatesKeyExpiredYesterday()
    {
        await SeedDefaultPreconditionsIfMissingAsync("any-consumer");
        await PostCreateKeyAsync(expiresAt: DateTimeOffset.UtcNow.AddDays(-1));
    }

    [When(@"Consumer 建立金鑰，到期時間為 5 年後")]
    public async Task WhenConsumerCreatesKeyExpiresIn5Years()
    {
        await SeedDefaultPreconditionsIfMissingAsync("any-consumer");
        await PostCreateKeyAsync(expiresAt: DateTimeOffset.UtcNow.AddYears(5));
    }

    [When(@"Consumer 建立金鑰，到期時間恰為現在")]
    public async Task WhenConsumerCreatesKeyExpiringExactlyNow()
    {
        await SeedDefaultPreconditionsIfMissingAsync("any-consumer");
        var now = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        await PostCreateKeyAsync(expiresAt: now);
    }

    [When(@"Consumer 建立金鑰，到期時間恰為最大允許有效期")]
    public async Task WhenConsumerCreatesKeyExpiringAtMaxValidity()
    {
        await SeedDefaultPreconditionsIfMissingAsync("any-consumer");
        var now = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        await PostCreateKeyAsync(expiresAt: now.AddDays(PlatformSettings.Defaults.MaxKeyValidityDaysProduction));
    }

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"金鑰狀態為 Active")]
    public void ThenKeyStatusIsActive()
    {
        _ctx.Response!.StatusCode.Should().Be(System.Net.HttpStatusCode.Created);

        // ADR-006: assert raw JSON literal to lock the wire-format string,
        // not just the round-tripped enum value.
        using var doc = JsonDocument.Parse(_ctx.ResponseBody!);
        doc.RootElement.GetProperty("lifecycleStatus").GetString().Should().Be("Active");

        var keyId = doc.RootElement.GetProperty("keyId").GetGuid();

        Db.ApiKeys.Any(k => k.Id == keyId).Should().BeTrue("the created key must be persisted");

        _ctx.Response.Headers.Location.Should().NotBeNull();
        _ctx.Response.Headers.Location!.ToString().Should().EndWith($"/keys/{keyId}");
    }

    [Then(@"系統產生 KeyCreated 事件，包含 keyId、consumerId、tenantId、name、environment、scopes、keyPrefix、expiresAt、policyId")]
    public void ThenKeyCreatedEventIsPublished()
    {
        var body = JsonSerializer.Deserialize<CreateApiKeyResponse>(_ctx.ResponseBody!, JsonOptions);
        body.Should().NotBeNull();

        using var payload = Db.RequireOutboxEvent("KeyCreated", body!.KeyId);
        var root = payload.RootElement;
        root.GetProperty("keyId").GetGuid().Should().Be(body!.KeyId);
        root.GetProperty("consumerId").GetString().Should().Be(body.ConsumerId);
        root.GetProperty("tenantId").GetString().Should().Be(body.TenantId);
        root.GetProperty("name").GetString().Should().Be(body.Name);
        root.GetProperty("environment").GetString().Should().Be(body.Environment);
        root.GetProperty("scopes").EnumerateArray().Select(scope => scope.GetString())
            .Should().Equal(body.Scopes);
        root.GetProperty("keyPrefix").GetString().Should().Be(body.KeyPrefix);
        root.GetProperty("expiresAt").GetDateTimeOffset().Should().Be(body.ExpiresAt);
        root.GetProperty("policyId").GetGuid().Should().Be(body.PolicyId);
    }

    [Then(@"系統回傳金鑰明文（Display Once）")]
    public void ThenRawKeyIsReturned()
    {
        var body = JsonSerializer.Deserialize<CreateApiKeyResponse>(_ctx.ResponseBody!, JsonOptions);
        body.Should().NotBeNull();
        body!.RawKey.Should().NotBeNullOrEmpty();
        body.RawKey.Should().StartWith("apk_");

        // Success-scenario seed is tenant-A / Production, so KeyPrefix is a deterministic
        // wire value: apk_{first 12 alphanumerics of tenantId, lowercased}_{env abbr} = apk_tenanta_prod.
        body.KeyPrefix.Should().Be("apk_tenanta_prod");
        body.RawKey.Should().StartWith(body.KeyPrefix + "_");

        // truncatedKey: display-safe suffix "..." + last 4 of rawKey (api-spec.md §2.2).
        body.TruncatedKey.Should().MatchRegex(@"^\.\.\..{4}$");
        body.TruncatedKey.Should().Be("..." + body.RawKey[^4..]);
    }

    [Then(@"同一交易內建立預設 AccessPolicy")]
    public void ThenDefaultAccessPolicyIsCreated()
    {
        var body = JsonSerializer.Deserialize<CreateApiKeyResponse>(_ctx.ResponseBody!, JsonOptions);
        body.Should().NotBeNull();

        var policyId = body!.PolicyId;
        var exists = Db.AccessPolicies.Any(p => p.Id == policyId);
        exists.Should().BeTrue();
    }

    [Then(@"建立失敗，錯誤原因為「(.*)」")]
    public void ThenCreateFailsWithReason(string reason)
    {
        var map = new Dictionary<string, (HttpStatusCode Status, string ErrorCode)>
        {
            // API wire contract — keep literals here to lock external HTTP error codes.
            // Production code uses *FailureCodes.* constants; this map intentionally
            // re-states the strings so a constant value drift would surface as a test failure.
            ["租戶不存在"] = (HttpStatusCode.NotFound, "TENANT_NOT_FOUND"),
            ["租戶未啟用"] = (HttpStatusCode.Forbidden, "TENANT_SUSPENDED"),
            ["Consumer 不屬於該租戶"] = (HttpStatusCode.NotFound, "CONSUMER_NOT_FOUND"),
            ["超過金鑰數量上限"] = (HttpStatusCode.Conflict, "KEY_LIMIT_EXCEEDED"),
            ["金鑰名稱重複"] = (HttpStatusCode.Conflict, "KEY_NAME_DUPLICATE"),
            ["Scope 不存在"] = (HttpStatusCode.UnprocessableEntity, "SCOPE_NOT_FOUND"),
            ["至少需要一個 Scope"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:scopes_empty"),
            ["到期時間必須在未來"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:expires_at_past"),
            ["環境不合法"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:environment_invalid"),
            ["超過最大允許有效期"] = (HttpStatusCode.UnprocessableEntity, "EXPIRES_AT_EXCEEDS_MAX"),
            ["租戶名稱不可為空"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:name_empty"),
            ["租戶名稱已存在"] = (HttpStatusCode.Conflict, "TENANT_NAME_DUPLICATE"),
            ["規則名稱不可為空"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:name_empty"),
            ["規則名稱已存在"] = (HttpStatusCode.Conflict, "RULE_NAME_DUPLICATE"),
            ["condition 結構不合法"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:condition_invalid"),
            ["cooldown 必須大於 0"] = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:cooldown_not_positive"),
        };

        var entry = map.First(kv => reason.StartsWith(kv.Key, StringComparison.Ordinal));
        var (expectedStatus, expectedErrorCode) = entry.Value;

        // RFC 9457 Problem Details wire contract (api-spec.md §2.2). Locks every failure scenario
        // that uses this step.
        ProblemAssertions.RequireProblem(_ctx.Response!, _ctx.ResponseBody!, expectedStatus, expectedErrorCode);
    }
}
