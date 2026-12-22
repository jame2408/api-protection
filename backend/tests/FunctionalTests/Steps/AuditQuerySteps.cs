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

    // -------------------------------------------------------------------------
    // When
    // -------------------------------------------------------------------------

    [When(@"查詢 ""([^""]*)"" 的審計記錄")]
    public Task WhenSearching(string tenantId) => SearchAsync(tenantId, string.Empty);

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

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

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
