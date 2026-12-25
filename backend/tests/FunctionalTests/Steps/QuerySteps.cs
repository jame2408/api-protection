using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.Monitoring.Domain;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>Steps of 22_Queries.feature. Assertions go against the wire JSON, field by field.</summary>
[Binding]
public class QuerySteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;
    private readonly List<JsonElement> _pages = [];
    private readonly Dictionary<string, Guid> _alerts = new();
    private readonly Dictionary<string, Guid> _alertKeys = new();
    private readonly Dictionary<string, Guid> _rules = new();

    private AppDbContext Db => _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private string TenantUrl => $"/api/v1/tenants/{_ctx.CurrentTenantId}";

    private JsonElement Body => JsonSerializer.Deserialize<JsonElement>(_ctx.ResponseBody!);

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"租戶 ""([^""]*)"" 有 (\d+) 個 Consumer，另一個租戶有 (\d+) 個")]
    public async Task GivenConsumers(string tenantId, int own, int others)
    {
        _ctx.CurrentTenantId = tenantId;
        _ctx.AddSeedTenant(tenantId);
        _ctx.AddSeedTenant("tenant-other");
        for (var i = 0; i < own; i++)
            _ctx.AddSeedConsumer($"consumer-{i}", tenantId);
        for (var i = 0; i < others; i++)
            _ctx.AddSeedConsumer($"foreign-{i}", "tenant-other");
        await Db.SaveChangesAsync();
    }

    [Given(@"""([^""]*)"" 有下列金鑰")]
    public async Task GivenConsumerHasKeys(string consumerId, DataTable table)
    {
        _ctx.CurrentTenantId = "tenant-A";
        var hasher = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<IApiKeyHasher>();
        foreach (var row in table.Rows)
        {
            var (key, rawKey) = ApiKey.Create(
                consumerId, _ctx.CurrentTenantId, row["name"], row["environment"], ["seed:read"],
                DateTimeOffset.UtcNow.AddDays(30), Guid.NewGuid(), hasher);
            Db.ApiKeys.Add(key);
            Db.Entry(key).Property(k => k.Status).CurrentValue = Enum.Parse<ApiKeyStatus>(row["status"]);
            _ctx.SeededKeys[row["name"]] = key.Id;
            _ctx.SeededRawKeys[row["name"]] = rawKey;
        }

        await Db.SaveChangesAsync();
    }

    [Given(@"金鑰 ""([^""]*)"" 最後使用時間為 ""([^""]*)""")]
    public async Task GivenKeyWasLastUsedAt(string keyAlias, string timestamp)
    {
        var keyId = _ctx.SeededKeys[keyAlias];
        var usedAt = DateTimeOffset.Parse(timestamp, CultureInfo.InvariantCulture);
        await Db.Database.ExecuteSqlAsync(
            $"""INSERT INTO "ApiKeyUsage" ("KeyId", "LastUsedAt") VALUES ({keyId}, {usedAt})""");
    }

    [Given(@"偵測規則 ""([^""]*)"" 為啟用、""([^""]*)"" 為停用")]
    public async Task GivenRules(string active, string inactive)
    {
        AddRule(active);
        AddRule(inactive).SetActive(false, DateTimeOffset.UtcNow);
        await Db.SaveChangesAsync();
    }

    [Given(@"租戶 ""([^""]*)"" 有下列警報")]
    public async Task GivenAlerts(string tenantId, DataTable table)
    {
        _ctx.CurrentTenantId = tenantId;
        var rule = AddRule($"rule-of-{tenantId}");
        foreach (var row in table.Rows)
        {
            if (!_alertKeys.TryGetValue(row["key"], out var keyId))
                _alertKeys[row["key"]] = keyId = Guid.NewGuid();
            var alert = SecurityAlert.Raise(
                tenantId, rule.Id, keyId, Enum.Parse<Severity>(row["severity"]),
                new AlertDetails("AUTH_FAILURE_COUNT", 50, 87, TimeSpan.FromMinutes(1)), DateTimeOffset.UtcNow);
            if (row["status"] == nameof(AlertStatus.Resolved))
                alert.Resolve("security-admin-1", "seed", DateTimeOffset.UtcNow);
            Db.SecurityAlerts.Add(alert);
            _alerts[row["alias"]] = alert.Id;
        }

        await Db.SaveChangesAsync();
    }

    private DetectionRule AddRule(string name)
    {
        var rule = DetectionRule.Create(
            name,
            new RuleCondition(
                MetricType.AuthFailureCount, TimeSpan.FromMinutes(1), RuleOperator.Gt,
                new RuleThreshold(ThresholdType.Static, 50)),
            RuleAction.Lock,
            TimeSpan.FromMinutes(10),
            DateTimeOffset.UtcNow);
        Db.DetectionRules.Add(rule);
        _rules[name] = rule.Id;

        return rule;
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"操作者查詢租戶 ""([^""]*)""")]
    public Task WhenQueryingTenant(string tenantId) => GetAsync($"/api/v1/admin/tenants/{tenantId}");

    [When(@"操作者查詢 Consumer 列表")]
    public Task WhenListingConsumers() => GetAsync($"{TenantUrl}/consumers");

    [When(@"操作者以每頁 (\d+) 筆逐頁查詢 Consumer 列表")]
    public Task WhenPagingConsumers(int pageSize) => GetAllPagesAsync($"{TenantUrl}/consumers", pageSize);

    [When(@"操作者查詢 Consumer ""([^""]*)""")]
    public Task WhenQueryingConsumer(string consumerId) => GetAsync($"{TenantUrl}/consumers/{consumerId}");

    [When(@"操作者查詢 ""([^""]*)"" 的金鑰列表，條件為 ""([^""]*)""")]
    public Task WhenListingKeys(string consumerId, string query)
        => GetAsync($"{TenantUrl}/consumers/{consumerId}/keys?{query}");

    [When(@"操作者以每頁 (\d+) 筆逐頁查詢 ""([^""]*)"" 的金鑰列表")]
    public Task WhenPagingKeys(int pageSize, string consumerId)
        => GetAllPagesAsync($"{TenantUrl}/consumers/{consumerId}/keys", pageSize);

    [When(@"操作者查詢金鑰 ""([^""]*)""")]
    public Task WhenQueryingKey(string keyAlias)
        // 路徑租戶取自操作者情境：跨租戶場景用操作者自己的租戶路徑。
        => GetAsync($"/api/v1/tenants/{TenantOfActor()}/keys/{_ctx.SeededKeys[keyAlias]}");

    [When(@"操作者查詢金鑰 ""([^""]*)"" 的存取策略")]
    public Task WhenQueryingPolicy(string keyAlias)
        => GetAsync($"{TenantUrl}/keys/{_ctx.SeededKeys[keyAlias]}/policy");

    [When(@"操作者查詢偵測規則列表，條件為 ""([^""]*)""")]
    public Task WhenListingRules(string query) => GetAsync($"/api/v1/admin/detection-rules?{query}");

    [When(@"操作者建立一條偵測規則")]
    public async Task WhenCreatingRule()
    {
        _ctx.Response = await _ctx.Client.PostAsJsonAsync(
            "/api/v1/admin/detection-rules",
            new
            {
                name = "tenant-rule",
                condition = new
                {
                    metric = "AUTH_FAILURE_COUNT",
                    window = "PT1M",
                    @operator = "GT",
                    threshold = new { type = "static", value = 50 }
                },
                action = "Lock",
                cooldown = "PT10M"
            });
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    [When(@"操作者查詢警報列表")]
    public Task WhenListingAlerts() => GetAsync($"{TenantUrl}/alerts");

    [When(@"操作者查詢警報列表，條件為 status ""([^""]*)""、severity ""([^""]*)""、金鑰 ""([^""]*)""")]
    public Task WhenFilteringAlerts(string status, string severity, string key)
        => GetAsync($"{TenantUrl}/alerts?status={status}&severity={severity}&keyId={_alertKeys[key]}");

    private string TenantOfActor()
    {
        var payload = _ctx.AuthToken.Split('.')[1];
        var claims = JsonSerializer.Deserialize<JsonElement>(
            System.Buffers.Text.Base64Url.DecodeFromChars(payload));

        return claims.TryGetProperty("tenantId", out var tenantId) ? tenantId.GetString()! : _ctx.CurrentTenantId;
    }

    private async Task GetAsync(string url)
    {
        _ctx.Response = await _ctx.Client.GetAsync(url);
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private async Task GetAllPagesAsync(string url, int pageSize)
    {
        string? cursor = null;
        do
        {
            await GetAsync($"{url}?pageSize={pageSize}" + (cursor is null ? "" : $"&cursor={cursor}"));
            _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
            _pages.Add(Body);
            cursor = Body.GetProperty("pagination").GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && _pages.Count < 10);
    }

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"查詢被拒絕，回應為 404 NOT_FOUND")]
    public void ThenNotFound()
        => ProblemAssertions.RequireProblem(
            _ctx.Response!, _ctx.ResponseBody!, HttpStatusCode.NotFound, "NOT_FOUND");

    [Then(@"回應的租戶資料與 ""([^""]*)"" 相符")]
    public async Task ThenTenantMatches(string tenantId)
    {
        var tenant = await Db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenantId);
        var body = OkBody("tenantId", "name", "status", "createdAt");

        body.GetProperty("tenantId").GetString().Should().Be(tenantId);
        body.GetProperty("name").GetString().Should().Be(tenant.Name);
        body.GetProperty("status").GetString().Should().Be("Active");
        body.GetProperty("createdAt").GetDateTimeOffset().Should().Be(tenant.CreatedAt);
    }

    [Then(@"回應的 Consumer 資料與 ""([^""]*)"" 相符")]
    public async Task ThenConsumerMatches(string consumerId)
    {
        var consumer = await Db.Consumers.AsNoTracking().SingleAsync(c => c.Id == consumerId);
        var body = OkBody("consumerId", "tenantId", "name", "description", "createdAt");

        body.GetProperty("consumerId").GetString().Should().Be(consumerId);
        body.GetProperty("tenantId").GetString().Should().Be(consumer.TenantId);
        body.GetProperty("name").GetString().Should().Be(consumer.Name);
        body.GetProperty("description").GetString().Should().Be(consumer.Description);
        body.GetProperty("createdAt").GetDateTimeOffset().Should().Be(consumer.CreatedAt);
    }

    [Then(@"共 (\d+) 頁取得 ""([^""]*)"" 的 (\d+) 個 Consumer，totalCount 為 (\d+)")]
    public async Task ThenConsumerPages(int pages, string tenantId, int count, int total)
    {
        var expected = await Db.Consumers.Where(c => c.TenantId == tenantId).Select(c => c.Id).ToListAsync();
        expected.Should().HaveCount(count);

        AssertPages(pages, total, "consumerId").Should().BeEquivalentTo(expected);
    }

    [Then(@"共 (\d+) 頁取得 (\d+) 把不重複的金鑰，totalCount 為 (\d+)")]
    public void ThenKeyPages(int pages, int count, int total)
        => AssertPages(pages, total, "keyId").Should().HaveCount(count)
            .And.BeEquivalentTo(_ctx.SeededKeys.Values.Select(id => id.ToString()));

    private List<string> AssertPages(int pages, int total, string idProperty)
    {
        _pages.Should().HaveCount(pages);
        foreach (var page in _pages)
        {
            var pagination = page.GetProperty("pagination");
            pagination.GetProperty("totalCount").GetInt32().Should().Be(total);
            pagination.GetProperty("hasMore").GetBoolean().Should()
                .Be(pagination.GetProperty("nextCursor").GetString() is not null);
        }

        var ids = _pages.SelectMany(p => p.GetProperty("data").EnumerateArray())
            .Select(item => item.GetProperty(idProperty).GetString()!)
            .ToList();
        ids.Should().OnlyHaveUniqueItems();

        return ids;
    }

    [Then(@"列表只含金鑰 ""([^""]*)""")]
    public async Task ThenOnlyKey(string keyAlias)
    {
        var key = await Db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == _ctx.SeededKeys[keyAlias]);
        var item = SingleItem(
            "keyId", "name", "keyPrefix", "truncatedKey", "environment", "scopes", "lifecycleStatus", "suspendedBySecurity",
            "createdAt", "expiresAt", "lastUsedAt", "grantId",
            "credentialType", "algorithm", "publicKeyThumbprint");

        item.GetProperty("keyId").GetGuid().Should().Be(key.Id);
        item.GetProperty("name").GetString().Should().Be(keyAlias);
        item.GetProperty("keyPrefix").GetString().Should().Be(key.KeyPrefix);
        item.GetProperty("truncatedKey").GetString().Should().Be("..." + _ctx.SeededRawKeys[keyAlias][^4..]);
        item.GetProperty("lifecycleStatus").GetString().Should().Be("Active");
        item.GetProperty("lastUsedAt").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Then(@"回應為 ""([^""]*)"" 的完整詳情，最後使用時間為 ""([^""]*)""")]
    public async Task ThenKeyDetail(string keyAlias, string lastUsedAt)
    {
        var key = await Db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == _ctx.SeededKeys[keyAlias]);
        var body = OkBody(
            "keyId", "consumerId", "tenantId", "name", "keyPrefix", "truncatedKey", "environment", "scopes",
            "lifecycleStatus", "suspendedBySecurity", "policyId", "createdAt", "expiresAt", "lastUsedAt", "successorKeyId",
            "predecessorKeyId", "graceDeadline", "grantId", "credentialType", "algorithm", "publicKeyThumbprint");

        body.GetProperty("keyId").GetGuid().Should().Be(key.Id);
        body.GetProperty("consumerId").GetString().Should().Be(key.ConsumerId);
        body.GetProperty("tenantId").GetString().Should().Be(key.TenantId);
        body.GetProperty("name").GetString().Should().Be(keyAlias);
        body.GetProperty("keyPrefix").GetString().Should().Be(key.KeyPrefix);
        body.GetProperty("truncatedKey").GetString().Should().Be("..." + _ctx.SeededRawKeys[keyAlias][^4..]);
        body.GetProperty("environment").GetString().Should().Be("Production");
        body.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()).Should().Equal("seed:read");
        body.GetProperty("lifecycleStatus").GetString().Should().Be("Active");
        body.GetProperty("policyId").GetGuid().Should().Be(key.PolicyId);
        body.GetProperty("createdAt").GetDateTimeOffset().Should().Be(key.CreatedAt);
        body.GetProperty("expiresAt").GetDateTimeOffset().Should().Be(key.ExpiresAt);
        body.GetProperty("lastUsedAt").GetDateTimeOffset().Should()
            .Be(DateTimeOffset.Parse(lastUsedAt, CultureInfo.InvariantCulture));
        body.GetProperty("successorKeyId").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("predecessorKeyId").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("graceDeadline").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Then(@"回應不含任何金鑰秘密")]
    public async Task ThenNoSecrets()
    {
        var hashes = await Db.ApiKeys.AsNoTracking().Select(k => k.KeyHash).ToListAsync();

        _ctx.ResponseBody.Should().NotContainEquivalentOf("keyHash").And.NotContainEquivalentOf("rawKey");
        hashes.Concat(_ctx.SeededRawKeys.Values).Should()
            .NotContain(secret => _ctx.ResponseBody!.Contains(secret, StringComparison.Ordinal));
    }

    [Then(@"回應為 ""([^""]*)"" 的系統預設存取策略")]
    public async Task ThenDefaultPolicy(string keyAlias)
    {
        var keyId = _ctx.SeededKeys[keyAlias];
        var policy = await Db.AccessPolicies.AsNoTracking().SingleAsync(p => p.KeyId == keyId);
        var body = OkBody("policyId", "keyId", "tenantId", "ipAllowlist", "rateLimitConfig");

        body.GetProperty("policyId").GetGuid().Should().Be(policy.Id);
        body.GetProperty("keyId").GetGuid().Should().Be(keyId);
        body.GetProperty("tenantId").GetString().Should().Be(_ctx.CurrentTenantId);
        body.GetProperty("ipAllowlist").GetArrayLength().Should().Be(0);
        var limit = body.GetProperty("rateLimitConfig");
        limit.GetProperty("quotaLimit").GetInt32().Should().Be(10000);
        limit.GetProperty("quotaPeriod").GetString().Should().Be("PT1H");
        limit.GetProperty("rateLimit").GetInt32().Should().Be(100);
        limit.GetProperty("burstLimit").GetInt32().Should().Be(150);
    }

    [Then(@"列表只含規則 ""([^""]*)""")]
    public void ThenOnlyRule(string name)
    {
        var item = SingleItem("ruleId", "name", "condition", "action", "cooldown", "isActive", "createdAt");

        item.GetProperty("ruleId").GetGuid().Should().Be(_rules[name]);
        item.GetProperty("name").GetString().Should().Be(name);
        item.GetProperty("condition").GetProperty("metric").GetString().Should().Be("AUTH_FAILURE_COUNT");
        item.GetProperty("isActive").GetBoolean().Should().BeFalse();
    }

    [Then(@"沒有任何偵測規則被建立")]
    public async Task ThenNoRuleCreated() => (await Db.DetectionRules.CountAsync()).Should().Be(0);

    [Then(@"列表只含警報 ""([^""]*)""，附規則名稱與量測細節")]
    public void ThenOnlyAlert(string alias)
    {
        var item = SingleItem(
            "alertId", "tenantId", "ruleId", "ruleName", "keyId", "severity", "status", "detectedAt", "details");

        item.GetProperty("alertId").GetGuid().Should().Be(_alerts[alias]);
        item.GetProperty("tenantId").GetString().Should().Be(_ctx.CurrentTenantId);
        item.GetProperty("ruleName").GetString().Should().Be($"rule-of-{_ctx.CurrentTenantId}");
        item.GetProperty("severity").GetString().Should().Be("High");
        item.GetProperty("status").GetString().Should().Be("Open");
        var details = item.GetProperty("details");
        details.GetProperty("metric").GetString().Should().Be("AUTH_FAILURE_COUNT");
        details.GetProperty("threshold").GetDouble().Should().Be(50);
        details.GetProperty("actual").GetDouble().Should().Be(87);
        details.GetProperty("window").GetString().Should().Be("PT1M");
    }

    /// <summary>A 200 body with exactly the documented properties (api-spec.md).</summary>
    private JsonElement OkBody(params string[] properties)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        var body = Body;
        body.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(properties);

        return body;
    }

    private JsonElement SingleItem(params string[] properties)
    {
        var body = OkBody("data", "pagination");
        body.GetProperty("pagination").GetProperty("totalCount").GetInt32().Should().Be(1);
        var item = body.GetProperty("data").EnumerateArray().Should().ContainSingle().Subject;
        item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(properties);

        return item;
    }
}
