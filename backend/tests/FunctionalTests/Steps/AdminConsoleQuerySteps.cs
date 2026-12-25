using System.Globalization;
using System.Net;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.TenantManagement.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

/// <summary>Steps of 23_AdminConsoleQueries.feature. Assertions go against the wire JSON.</summary>
[Binding]
public class AdminConsoleQuerySteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;
    private readonly List<JsonElement> _pages = [];

    private AppDbContext Db => _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    private JsonElement Body => JsonSerializer.Deserialize<JsonElement>(_ctx.ResponseBody!);

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"系統有下列租戶")]
    public async Task GivenTenants(DataTable table)
    {
        // 建立時間隨列遞增，列表順序才可預期。
        var createdAt = DateTimeOffset.UtcNow.AddDays(-1);
        foreach (var row in table.Rows)
        {
            createdAt = createdAt.AddMinutes(1);
            var tenant = Tenant.Create(row["tenantId"], row["name"], createdAt);
            if (row["status"] == nameof(TenantStatus.Suspended))
                tenant.Suspend("seed", DateTimeOffset.UtcNow);
            Db.Tenants.Add(tenant);
        }

        await Db.SaveChangesAsync();
    }

    [Given(@"系統有下列金鑰")]
    public async Task GivenKeys(DataTable table)
    {
        var hasher = _ctx.ServiceScope!.ServiceProvider.GetRequiredService<IApiKeyHasher>();
        var lastUsed = new List<(Guid KeyId, DateTimeOffset At)>();
        foreach (var row in table.Rows)
        {
            var (key, rawKey) = ApiKey.Create(
                row["consumerId"], row["tenantId"], row["name"], row["environment"], ["seed:read"],
                Date(row["expiresAt"]), Guid.NewGuid(), hasher);
            Db.ApiKeys.Add(key);
            Db.Entry(key).Property(k => k.Status).CurrentValue = Enum.Parse<ApiKeyStatus>(row["status"]);
            Db.Entry(key).Property(k => k.CreatedAt).CurrentValue = Date(row["createdAt"]);
            _ctx.SeededKeys[row["name"]] = key.Id;
            _ctx.SeededRawKeys[row["name"]] = rawKey;
            if (row["lastUsedAt"].Length > 0)
                lastUsed.Add((key.Id, Date(row["lastUsedAt"])));
        }

        await Db.SaveChangesAsync();
        foreach (var (keyId, at) in lastUsed)
        {
            await Db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "ApiKeyUsage" ("KeyId", "LastUsedAt") VALUES ({keyId}, {at})""");
        }
    }

    private static DateTimeOffset Date(string value)
        => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    [Given(@"操作者為 System 服務")]
    public void GivenSystemActor()
        => _ctx.AuthenticateAs(TestTokenFactory.CreateSystemToken());

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"操作者查詢租戶列表，條件為 ""([^""]*)""")]
    public Task WhenListingTenants(string query) => GetAsync($"/api/v1/admin/tenants?{query}");

    [When(@"操作者查詢租戶列表，名稱包含 ""([^""]*)""")]
    public Task WhenSearchingTenantsByName(string name)
        => GetAsync($"/api/v1/admin/tenants?name={Uri.EscapeDataString(name)}");

    [When(@"操作者以每頁 (\d+) 筆逐頁查詢租戶列表")]
    public Task WhenPagingTenants(int pageSize) => GetAllPagesAsync("/api/v1/admin/tenants", pageSize);

    [When(@"操作者搜尋 ""([^""]*)"" 的金鑰，條件為 ""([^""]*)""")]
    public Task WhenSearchingKeys(string tenantId, string query)
        => GetAsync($"/api/v1/tenants/{tenantId}/keys?{query}");

    [When(@"操作者以每頁 (\d+) 筆逐頁搜尋 ""([^""]*)"" 的金鑰")]
    public Task WhenPagingTenantKeys(int pageSize, string tenantId)
        => GetAllPagesAsync($"/api/v1/tenants/{tenantId}/keys", pageSize);

    [When(@"操作者查詢 scope 清單")]
    public Task WhenListingScopes() => GetAsync("/api/v1/scopes");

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

    [Then(@"共 (\d+) 頁，租戶依序為 ""([^""]*)""")]
    public void ThenTenantPages(int pages, string tenantIds)
        => AssertPages(pages, tenantIds.Split(',').Length)
            .Select(TenantId).Should().Equal(tenantIds.Split(','));

    [Then(@"租戶列表依序為 ""([^""]*)""")]
    public void ThenTenants(string tenantIds)
        => SinglePage(tenantIds.Split(',').Length)
            .Select(TenantId).Should().Equal(tenantIds.Split(','));

    [Then(@"共 (\d+) 頁，金鑰依序為 ""([^""]*)""")]
    public void ThenKeyPages(int pages, string names)
        => AssertPages(pages, names.Split(',').Length)
            .Select(item => item.GetProperty("name").GetString()).Should().Equal(names.Split(','));

    [Then(@"金鑰搜尋結果依序為 ""([^""]*)""")]
    public void ThenKeys(string names)
        => SinglePage(names.Split(',').Length)
            .Select(item => item.GetProperty("name").GetString()).Should().Equal(names.Split(','));

    [Then(@"每把金鑰附所屬 Consumer 與列表欄位")]
    public async Task ThenKeyItems()
    {
        foreach (var item in _pages.SelectMany(p => p.GetProperty("data").EnumerateArray()))
        {
            item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
                "keyId", "consumerId", "name", "keyPrefix", "truncatedKey", "environment", "scopes",
                "lifecycleStatus", "suspendedBySecurity", "createdAt", "expiresAt", "lastUsedAt", "grantId",
                "credentialType", "algorithm", "publicKeyThumbprint");

            var keyId = item.GetProperty("keyId").GetGuid();
            var key = await Db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == keyId);
            item.GetProperty("consumerId").GetString().Should().Be(key.ConsumerId);
        }
    }

    [Then(@"Consumer 列表只含 ""([^""]*)""")]
    public void ThenConsumers(string consumerId)
        => SinglePage(1).Select(item => item.GetProperty("consumerId").GetString()).Should().Equal(consumerId);

    [Then(@"scope 清單依序為 ""([^""]*)""")]
    public void ThenScopes(string scopes)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        Body.EnumerateObject().Select(p => p.Name).Should().Equal("data");
        Body.GetProperty("data").EnumerateArray().Select(s => s.GetProperty("name").GetString())
            .Should().Equal(scopes.Split(','));
    }

    private static string? TenantId(JsonElement item)
    {
        item.EnumerateObject().Select(p => p.Name).Should()
            .BeEquivalentTo("tenantId", "name", "status", "createdAt");

        return item.GetProperty("tenantId").GetString();
    }

    private JsonElement.ArrayEnumerator SinglePage(int total)
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK, _ctx.ResponseBody);
        Body.GetProperty("pagination").GetProperty("totalCount").GetInt32().Should().Be(total);

        return Body.GetProperty("data").EnumerateArray();
    }

    private IEnumerable<JsonElement> AssertPages(int pages, int total)
    {
        _pages.Should().HaveCount(pages);
        foreach (var page in _pages)
        {
            var pagination = page.GetProperty("pagination");
            pagination.GetProperty("totalCount").GetInt32().Should().Be(total);
            pagination.GetProperty("hasMore").GetBoolean().Should()
                .Be(pagination.GetProperty("nextCursor").GetString() is not null);
        }

        return _pages.SelectMany(p => p.GetProperty("data").EnumerateArray());
    }
}
