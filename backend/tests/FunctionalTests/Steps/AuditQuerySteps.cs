using System.Net;
using System.Text.Json;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;

namespace ApiKeyManagement.FunctionalTests.Steps;

[Binding]
public class AuditQuerySteps(FunctionalTestContext ctx)
{
    private readonly FunctionalTestContext _ctx = ctx;
    private List<AuditEntry> _expected = [];
    private string _tenantId = string.Empty;
    private int _pageSize;
    private string? _nextCursor;

    private AppDbContext Db =>
        _ctx.ServiceScope!.ServiceProvider.GetRequiredService<AppDbContext>();

    // -------------------------------------------------------------------------
    // Given
    // -------------------------------------------------------------------------

    [Given(@"""([^""]*)"" 有 (\d+) 筆審計記錄，""([^""]*)"" 有 (\d+) 筆")]
    public async Task GivenEntriesOfTwoTenants(string tenantA, int countA, string tenantB, int countB)
    {
        AddEntries(tenantA, countA);
        AddEntries(tenantB, countB);
        await Db.SaveChangesAsync();
    }

    [Given(@"""([^""]*)"" 有多筆審計記錄")]
    public async Task GivenVariedEntries(string tenantId)
    {
        _expected = AddEntries(tenantId, 3, AuditActions.KeyRevoked);
        // 每一組各只違反一個篩選條件。
        AddEntries(tenantId, 2, AuditActions.KeyCreated);
        AddEntries(tenantId, 2, AuditActions.KeyRevoked, age: TimeSpan.FromDays(8));
        AddEntries(tenantId, 2, AuditActions.KeyRevoked, resourceType: "AccessPolicy");
        AddEntries("tenant-B", 2, AuditActions.KeyRevoked);
        await Db.SaveChangesAsync();
    }

    [Given(@"""([^""]*)"" 有 (\d+) 筆審計記錄")]
    public async Task GivenEntries(string tenantId, int count)
    {
        _expected = AddEntries(tenantId, count)
            .OrderByDescending(e => e.OccurredAt)
            // PostgreSQL 的 uuid 順序等同標準字串表示的字典序。
            .ThenByDescending(e => e.EventId.ToString(), StringComparer.Ordinal)
            .ToList();
        await Db.SaveChangesAsync();
    }

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"查詢 ""([^""]*)"" 的審計記錄")]
    public Task WhenSearching(string tenantId) => SearchAsync(tenantId, string.Empty);

    [When(@"查詢 ""([^""]*)"" 的記錄，篩選 action = (\w+), timeFrom = (\d+) 天前, resourceType = ""([^""]*)""")]
    public Task WhenSearchingWithFilters(string tenantId, string action, int days, string resourceType)
    {
        var timeFrom = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-days).ToString("O"));

        return SearchAsync(tenantId, $"?action={action}&timeFrom={timeFrom}&resourceType={resourceType}");
    }

    [When(@"查詢 ""([^""]*)"" 的記錄，pageSize 為 (\d+)")]
    public Task WhenSearchingWithPageSize(string tenantId, int pageSize)
    {
        _tenantId = tenantId;
        _pageSize = pageSize;

        return SearchAsync(tenantId, $"?pageSize={pageSize}");
    }

    [When(@"使用 nextCursor 查詢下一頁")]
    public Task WhenFollowingTheCursor() =>
        SearchAsync(_tenantId, $"?pageSize={_pageSize}&cursor={Uri.EscapeDataString(_nextCursor!)}");

    // -------------------------------------------------------------------------
    // Then
    // -------------------------------------------------------------------------

    [Then(@"只回傳 ""([^""]*)"" 的記錄，不包含 ""([^""]*)"" 的資料")]
    public void ThenOnlyOwnTenantIsReturned(string tenantId, string otherTenantId)
    {
        using var body = SuccessBody();
        var data = body.RootElement.GetProperty("data").EnumerateArray().ToList();
        data.Should().HaveCount(20, "the default page size is 20");
        data.Select(e => e.GetProperty("tenantId").GetString()).Should()
            .OnlyContain(t => t == tenantId).And.NotContain(otherTenantId);
        body.RootElement.GetProperty("pagination").GetProperty("totalCount").GetInt32().Should().Be(50);
    }

    [Then(@"只回傳符合所有條件的記錄")]
    public void ThenOnlyMatchingEntriesAreReturned()
    {
        using var body = SuccessBody();
        EventIds(body).Should().BeEquivalentTo(_expected.Select(e => e.EventId));
        body.RootElement.GetProperty("pagination").GetProperty("totalCount").GetInt32()
            .Should().Be(_expected.Count);
    }

    [Then(@"回傳前 (\d+) 筆記錄和 nextCursor")]
    public void ThenFirstPageWithCursor(int count) => AssertPage(skip: 0, take: count);

    [Then(@"回傳第 (\d+)-(\d+) 筆記錄和下一個 nextCursor")]
    public void ThenNextPageWithCursor(int first, int last) => AssertPage(skip: first - 1, take: last - first + 1);

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private void AssertPage(int skip, int take)
    {
        using var body = SuccessBody();
        EventIds(body).Should().Equal(_expected.Skip(skip).Take(take).Select(e => e.EventId));
        var pagination = body.RootElement.GetProperty("pagination");
        pagination.GetProperty("hasMore").GetBoolean().Should().BeTrue();
        pagination.GetProperty("totalCount").GetInt32().Should().Be(_expected.Count);
        var nextCursor = pagination.GetProperty("nextCursor").GetString();
        nextCursor.Should().NotBeNullOrEmpty().And.NotBe(_nextCursor);
        _nextCursor = nextCursor;
    }

    private static List<Guid> EventIds(JsonDocument body) =>
        body.RootElement.GetProperty("data").EnumerateArray()
            .Select(e => e.GetProperty("eventId").GetGuid()).ToList();

    private List<AuditEntry> AddEntries(
        string tenantId, int count, string action = AuditActions.KeyCreated, string resourceType = "ApiKey",
        TimeSpan? age = null)
    {
        var newest = DateTimeOffset.UtcNow - (age ?? TimeSpan.FromMinutes(1));
        // timestamptz 只存到微秒。
        newest = newest.AddTicks(-(newest.Ticks % TimeSpan.TicksPerMicrosecond));
        var entries = Enumerable.Range(0, count)
            .Select(i => new AuditEntry
            {
                EventId = Guid.NewGuid(),
                TenantId = tenantId,
                ActorType = "User",
                ActorId = "user-admin-001",
                ActorName = "Ada",
                Action = action,
                ResourceType = resourceType,
                ResourceId = Guid.NewGuid().ToString(),
                SnapshotAfter = """{"status":"Active"}""",
                // 每三筆同一時間點：分頁必須靠 EventId 決定先後。
                OccurredAt = newest.AddSeconds(-(i / 3)),
                CorrelationId = Guid.NewGuid(),
            })
            .ToList();
        Db.AuditEntries.AddRange(entries);

        return entries;
    }

    private async Task SearchAsync(string tenantId, string queryString)
    {
        _ctx.Response = await _ctx.Client.GetAsync($"/api/v1/tenants/{tenantId}/audit-logs{queryString}");
        _ctx.ResponseBody = await _ctx.Response.Content.ReadAsStringAsync();
    }

    private JsonDocument SuccessBody()
    {
        _ctx.Response!.StatusCode.Should().Be(HttpStatusCode.OK);

        return JsonDocument.Parse(_ctx.ResponseBody!);
    }
}
