using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ApiKeyManagement.Audit.Domain;
using ApiKeyManagement.FunctionalTests.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

/// <summary>Audit endpoint cases that no .feature scenario exercises.</summary>
[Collection(MessagingTestGroup.Name)]
public class AuditApiTests(MessagingFixture fixture)
{
    private const string Logs = "/api/v1/tenants/tenant-api/audit-logs";

    [Fact]
    public async Task Search_ByAConsumer_IsForbidden()
    {
        using var client = CreateClient(TestTokenFactory.CreateConsumerToken(tenantId: "tenant-api"));

        using var response = await client.GetAsync(Logs);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Search_FiltersByActorResourceAndUpperTimeBound()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var resourceId = Guid.NewGuid().ToString();
        var now = new DateTimeOffset(2030, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var wanted = Entry(tenantId, "admin-1", resourceId, now);
        await SaveAsync(
            wanted,
            Entry(tenantId, "admin-2", resourceId, now),
            Entry(tenantId, "admin-1", Guid.NewGuid().ToString(), now),
            Entry(tenantId, "admin-1", resourceId, now.AddDays(1)));
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        using var response = await client.GetAsync(
            $"/api/v1/tenants/{tenantId}/audit-logs?actor=admin-1&resourceId={resourceId}"
            + "&timeTo=2030-06-01T12:00:00Z");

        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("eventId").GetGuid())
            .Should().Equal(wanted.EventId);
    }

    [Theory]
    [InlineData("?action=KEY_DESTROYED", "VALIDATION_ERROR:unknown_action")]
    [InlineData("?pageSize=0", "VALIDATION_ERROR:page_size_too_small")]
    [InlineData("?cursor=not-base64!", "VALIDATION_ERROR:cursor_invalid")]
    // base64url("[]") 與 base64url("{}")：解得開但不是游標。
    [InlineData("?cursor=W10", "VALIDATION_ERROR:cursor_invalid")]
    [InlineData("?cursor=e30", "VALIDATION_ERROR:cursor_invalid")]
    public async Task Search_WithAnInvalidParameter_IsRejected(string queryString, string errorCode)
    {
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        using var response = await client.GetAsync(Logs + queryString);

        ProblemAssertions.RequireProblem(
            response, await response.Content.ReadAsStringAsync(), HttpStatusCode.BadRequest, errorCode);
    }

    [Fact]
    public async Task Search_OnTheLastPage_HasNoCursor()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var now = DateTimeOffset.UnixEpoch;
        await SaveAsync(Entry(tenantId, "a", "r", now), Entry(tenantId, "a", "r", now));
        using var client = CreateClient(TestTokenFactory.CreateSecurityAdminToken());

        using var response = await client.GetAsync($"/api/v1/tenants/{tenantId}/audit-logs?pageSize=2");

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var pagination = body.RootElement.GetProperty("pagination");
        pagination.GetProperty("hasMore").GetBoolean().Should().BeFalse();
        pagination.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private static AuditEntry Entry(string tenantId, string actorId, string resourceId, DateTimeOffset at) => new()
    {
        EventId = Guid.NewGuid(),
        TenantId = tenantId,
        ActorType = "User",
        ActorId = actorId,
        ActorName = actorId,
        Action = AuditActions.KeyRevoked,
        ResourceType = "ApiKey",
        ResourceId = resourceId,
        OccurredAt = at,
        CorrelationId = Guid.NewGuid(),
    };

    private async Task SaveAsync(params AuditEntry[] entries)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AuditEntries.AddRange(entries);
        await db.SaveChangesAsync();
    }

    private HttpClient CreateClient(string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }
}
