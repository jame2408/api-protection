using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.Audit.ProcessAuditExports;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Reading the audit log, a download of it or the security events leaves a trace (api-spec.md §3.8).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class AuditAccessEventTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Events = "/api/v1/admin/security-events";

    public async Task InitializeAsync()
    {
        await FlushAsync();
        await ClearAsync();
    }

    public async Task DisposeAsync()
    {
        await FlushAsync();
        await ClearAsync();
    }

    [Fact]
    public async Task ReadingTheAuditLog_ADownload_AndTheSecurityEvents_AreRecordedByReason()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var admin = TestTokenFactory.CreateTenantAdminToken(sub: "reader", tenantId: tenantId);
        var platform = TestTokenFactory.CreateSecurityAdminToken(sub: "watcher");
        var logs = $"/api/v1/tenants/{tenantId}/audit-logs";
        var now = fixture.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();

        for (var i = 0; i < 3; i++)
            await ExpectAsync(HttpStatusCode.OK, HttpMethod.Get, logs, admin);
        using var requested = await ExpectAsync(
            HttpStatusCode.Accepted, HttpMethod.Post, $"{logs}/export", admin,
            new { timeFrom = now.AddDays(-1), timeTo = now.AddDays(1), format = "JSON" });
        var export = await requested.Content.ReadFromJsonAsync<JsonElement>();
        var download = $"{logs}/exports/{export.GetProperty("exportId").GetString()}";
        // 還沒產出檔案時只是查進度，不算下載。
        await ExpectAsync(HttpStatusCode.OK, HttpMethod.Get, download, admin);
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<IProcessAuditExportsHandler>().HandleAsync())
                .IsSuccess.Should().BeTrue();
        }

        await ExpectAsync(HttpStatusCode.OK, HttpMethod.Get, download, admin);
        await ExpectAsync(HttpStatusCode.OK, HttpMethod.Get, logs, platform);
        await ExpectAsync(HttpStatusCode.OK, HttpMethod.Get, Events, platform);
        await ExpectAsync(HttpStatusCode.Forbidden, HttpMethod.Get, Events, admin);
        await ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Get, $"{Events}?type=NO_SUCH_TYPE", platform);

        await FlushAsync();
        await using var reading = fixture.Factory.Services.CreateAsyncScope();
        var db = reading.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.SecurityEvents.AsNoTracking().Where(e => e.Type == "AUDIT_ACCESSED").ToListAsync();
        rows.GroupBy(e => (e.Reason, e.Subject, e.TenantId, e.TargetTenantId))
            .Select(g => (g.Key.Reason, g.Key.Subject, g.Key.TenantId, g.Key.TargetTenantId, g.Sum(e => e.Count)))
            .Should().BeEquivalentTo(
            [
                ("audit", "reader", tenantId, "", 3L),
                ("audit", "watcher", "", tenantId, 1L),
                ("export", "reader", tenantId, "", 1L),
                ("security_events", "watcher", "", "", 1L),
            ]);
        (await reading.ServiceProvider.GetRequiredService<IEvaluateSecurityAlertsHandler>().HandleAsync())
            .IsSuccess.Should().BeTrue();
        (await db.SecurityEventAlerts.CountAsync()).Should().Be(0);

        using var listed = await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Get, $"{Events}?type=AUDIT_ACCESSED", platform);
        (await listed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetArrayLength()
            .Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task WhenTheEventBufferIsFull_TheAuditLogIsStillReadable()
    {
        var channel = fixture.Factory.Services.GetRequiredService<SecurityEventChannel>();
        for (var i = 0; i <= SecurityEventChannel.Capacity; i++)
            channel.Record(new("RATE_LIMITED") { Reason = "user" });

        await ExpectAsync(
            HttpStatusCode.OK, HttpMethod.Get, "/api/v1/tenants/tenant-1/audit-logs",
            TestTokenFactory.CreateSecurityAdminToken(sub: "watcher"));

        while (channel.Reader.TryRead(out _))
        {
        }
    }

    private async Task<HttpResponseMessage> ExpectAsync(
        HttpStatusCode expected, HttpMethod method, string url, string token, object? body = null)
    {
        using var client = fixture.Factory.CreateClient();
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(expected, "{0} {1}", method, url);

        return response;
    }

    private async Task FlushAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
    }

    private async Task ClearAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.SecurityEvents.ExecuteDeleteAsync();
        await db.SecurityEventAlerts.ExecuteDeleteAsync();
    }
}
