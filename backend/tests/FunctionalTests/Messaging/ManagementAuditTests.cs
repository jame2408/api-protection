using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.Audit.RecordAuditEntry;
using ApiKeyManagement.Infrastructure.Messaging;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Management actions leave an audit entry saying who did what (audit-compliance.md §3.2).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class ManagementAuditTests(MessagingFixture fixture)
{
    private readonly string _actor = $"admin-{Guid.NewGuid():N}";

    [Fact]
    public async Task TenantAndConsumerChanges_AreAuditedInTheTenant()
    {
        var tenantId = (await SendAsync(HttpMethod.Post, "/api/v1/admin/tenants", new { name = _actor }))
            .GetProperty("tenantId").GetString()!;
        await SendAsync(HttpMethod.Post, $"/api/v1/admin/tenants/{tenantId}/suspend", new { reason = "unpaid" });
        await SendAsync(HttpMethod.Post, $"/api/v1/admin/tenants/{tenantId}/reactivate", null);
        var consumers = $"/api/v1/tenants/{tenantId}/consumers";
        var consumerId = (await SendAsync(HttpMethod.Post, consumers, new { name = "shop", description = "old" }))
            .GetProperty("consumerId").GetString()!;
        await SendAsync(HttpMethod.Put, $"{consumers}/{consumerId}", new { name = "store", description = "new" });
        await SendAsync(HttpMethod.Post, $"/api/v1/tenants/{tenantId}/audit-logs/export", new
        {
            timeFrom = "2030-01-01T00:00:00Z",
            timeTo = "2030-01-02T00:00:00Z",
            format = "CSV",
        });

        var entries = await AuditAsync(tenantId);

        entries.Select(e => e.Action).Should().BeEquivalentTo(
            "TENANT_CREATED", "TENANT_SUSPENDED", "TENANT_REACTIVATED", "CONSUMER_REGISTERED", "CONSUMER_UPDATED",
            "AUDIT_EXPORT_REQUESTED");
        entries.Should().OnlyContain(e => e.ActorId == _actor);
        var suspended = entries.Single(e => e.Action == "TENANT_SUSPENDED");
        (suspended.Before, suspended.After, suspended.Reason).Should().Be(
            ("""{"status": "Active"}""", """{"status": "Suspended"}""", "unpaid"));
        var updated = entries.Single(e => e.Action == "CONSUMER_UPDATED");
        Text(updated.Before, "name").Should().Be("shop");
        Text(updated.Before, "description").Should().Be("old");
        Text(updated.After, "name").Should().Be("store");
        Text(updated.After, "description").Should().Be("new");
        Text(entries.Single(e => e.Action == "AUDIT_EXPORT_REQUESTED").After, "format").Should().Be("Csv");
    }

    [Fact]
    public async Task RuleChanges_AreAuditedInThePlatform()
    {
        var created = await SendAsync(HttpMethod.Post, "/api/v1/admin/detection-rules", new
        {
            name = _actor,
            condition = new
            {
                metric = "AUTH_FAILURE_COUNT",
                window = "PT5M",
                @operator = "GT",
                threshold = new { type = "static", value = 10 },
            },
            action = "Notify",
            cooldown = "PT1H",
        });
        var rule = $"/api/v1/admin/detection-rules/{created.GetProperty("ruleId").GetString()}";
        await SendAsync(HttpMethod.Put, rule, new { cooldown = "PT2H" });
        await SendAsync(HttpMethod.Post, $"{rule}/toggle", new { isActive = false });

        var entries = await AuditAsync("platform");

        entries.Select(e => e.Action).Should().BeEquivalentTo(
            "DETECTION_RULE_CREATED", "DETECTION_RULE_UPDATED", "DETECTION_RULE_TOGGLED");
        var updated = entries.Single(e => e.Action == "DETECTION_RULE_UPDATED");
        Text(updated.Before, "cooldown").Should().Be("PT1H");
        Text(updated.After, "cooldown").Should().Be("PT2H");
        var toggled = entries.Single(e => e.Action == "DETECTION_RULE_TOGGLED");
        (toggled.Before, toggled.After).Should().Be(("""{"isActive": true}""", """{"isActive": false}"""));
    }

    [Fact]
    public async Task HandlingAnAlert_IsAuditedInItsTenant()
    {
        var tenantId = Guid.NewGuid().ToString();
        var alert = SecurityAlert.Raise(
            tenantId, Guid.NewGuid(), Guid.NewGuid(), Severity.High,
            new AlertDetails("AUTH_FAILURE_COUNT", 1, 2, TimeSpan.FromMinutes(5)), DateTimeOffset.UtcNow);
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SecurityAlerts.Add(alert);
            await db.SaveChangesAsync();
        }

        var url = $"/api/v1/tenants/{tenantId}/alerts/{alert.Id}";
        await SendAsync(HttpMethod.Post, $"{url}/acknowledge", null);
        await SendAsync(HttpMethod.Post, $"{url}/resolve", new { resolution = "rotated" });

        var entries = await AuditAsync(tenantId);

        entries.Select(e => e.Action).Should().BeEquivalentTo("ALERT_ACKNOWLEDGED", "ALERT_RESOLVED");
        entries.Should().OnlyContain(e => e.ActorId == _actor && e.ResourceId == alert.Id.ToString());
        var resolved = entries.Single(e => e.Action == "ALERT_RESOLVED");
        Text(resolved.Before, "status").Should().Be("Acknowledged");
        Text(resolved.After, "status").Should().Be("Resolved");
        Text(resolved.After, "resolution").Should().Be("rotated");
    }

    [Fact]
    public async Task SecurityAlertSettingsAndHandling_AreAuditedInThePlatform()
    {
        const string Settings = "/api/v1/admin/security-alert-settings";
        var alert = SecurityEventAlert.Raise(
            new SecurityAlertRule("KEY_GUESSING", true, 50, 5),
            new TargetActivity(_actor, 0, 50, 50, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null),
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.SecurityAlertSettings.ExecuteDeleteAsync();
            db.SecurityEventAlerts.Add(alert);
            await db.SaveChangesAsync();
        }

        var current = await SendAsync(HttpMethod.Get, Settings, null);
        var rules = current.GetProperty("rules");
        await SendAsync(HttpMethod.Put, Settings, new { cooldownMinutes = 30, rules, version = "0" });
        var url = $"/api/v1/admin/security-alerts/{alert.Id}";
        await SendAsync(HttpMethod.Post, $"{url}/acknowledge", null);
        await SendAsync(HttpMethod.Post, $"{url}/resolve", new { resolution = "blocked" });

        var entries = await AuditAsync("platform");

        entries.Select(e => e.Action).Should().BeEquivalentTo(
            "SECURITY_ALERT_SETTINGS_CHANGED", "SECURITY_ALERT_ACKNOWLEDGED", "SECURITY_ALERT_RESOLVED");
        entries.Should().OnlyContain(e => e.ActorId == _actor);
        var settings = entries.Single(e => e.Action == "SECURITY_ALERT_SETTINGS_CHANGED");
        settings.Before.Should().Contain("\"cooldownMinutes\": 60").And.Contain("KEY_GUESSING");
        settings.After.Should().Contain("\"cooldownMinutes\": 30");
        var acknowledged = entries.Single(e => e.Action == "SECURITY_ALERT_ACKNOWLEDGED");
        var resolved = entries.Single(e => e.Action == "SECURITY_ALERT_RESOLVED");
        new[] { acknowledged, resolved }.Should().OnlyContain(
            e => e.ResourceId == alert.Id.ToString() && Text(e.After, "target") == _actor);
        Text(acknowledged.Before, "status").Should().Be("Open");
        Text(acknowledged.After, "status").Should().Be("Acknowledged");
        Text(resolved.Before, "status").Should().Be("Acknowledged");
        Text(resolved.After, "status").Should().Be("Resolved");
        Text(resolved.After, "resolution").Should().Be("blocked");
        Text(resolved.After, "type").Should().Be("KEY_GUESSING");

        await using var cleanup = fixture.Factory.Services.CreateAsyncScope();
        var context = cleanup.ServiceProvider.GetRequiredService<AppDbContext>();
        await context.SecurityAlertSettings.ExecuteDeleteAsync();
        await context.SecurityEventAlerts.ExecuteDeleteAsync();
    }

    private static string? Text(string? snapshot, string name)
    {
        using var json = JsonDocument.Parse(snapshot!);

        return json.RootElement.GetProperty(name).GetString();
    }

    private async Task<JsonElement> SendAsync(HttpMethod method, string url, object? body)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokenFactory.CreatePlatformAdminToken(_actor));
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue("{0} {1}: {2}", method, url, text);
        using var json = JsonDocument.Parse(text.Length == 0 ? "{}" : text);

        return json.RootElement.Clone();
    }

    private sealed record Entry(
        string Action, string ActorId, string ResourceId, string? Before, string? After, string? Reason);

    // 直接把本測試操作者的 outbox 紀錄交給稽核 handler，不經 broker。
    private async Task<List<Entry>> AuditAsync(string tenantId)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var handler = scope.ServiceProvider.GetRequiredService<IRecordAuditEntryHandler>();
        var messages = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.TenantId == tenantId)
            .OrderBy(m => m.Sequence)
            .ToListAsync();

        foreach (var message in messages.Where(m => m.Actor!.Contains(_actor, StringComparison.Ordinal)))
            (await handler.HandleAsync(OutboxRelay.ToEnvelope(message))).IsSuccess.Should().BeTrue(message.EventType);

        return await db.AuditEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.ActorId == _actor)
            .OrderBy(e => e.OccurredAt)
            .Select(e => new Entry(e.Action, e.ActorId, e.ResourceId, e.SnapshotBefore, e.SnapshotAfter, e.Reason))
            .ToListAsync();
    }
}
