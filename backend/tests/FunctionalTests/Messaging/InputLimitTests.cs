using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>api-spec §2.7: each limit rejects one past it and admits exactly it.</summary>
[Collection(MessagingTestGroup.Name)]
public class InputLimitTests(MessagingFixture fixture)
{
    private sealed record Seed(string TenantId, string ConsumerId, Guid KeyId, Guid AlertId)
    {
        public string Tenant => $"/api/v1/tenants/{TenantId}";
        public string Key => $"{Tenant}/keys/{KeyId}";
    }

    private static string Text(int length) => new('a', length);

    [Fact]
    public async Task IpAllowlist_TakesAtMost500Entries()
    {
        var seed = await SeedAsync();
        object Body(int count) => new
        {
            ipAllowlist = Enumerable.Range(0, count).Select(i => $"10.{i / 250}.{i % 250}.1/32")
        };
        var url = $"{seed.Key}/policy/ip-allowlist";

        (await SendAsync(HttpMethod.Put, url, Body(501)))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:ip_allowlist_too_many"));
        (await SendAsync(HttpMethod.Put, url, Body(500))).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Scopes_TakeAtMost100Entries()
    {
        var seed = await SeedAsync();
        object Body(int count) => new
        {
            name = "many-scopes",
            environment = "Production",
            scopes = Enumerable.Range(0, count).Select(i => $"limit:{i}"),
            expiresAt = DateTimeOffset.UtcNow.AddDays(30)
        };
        var url = $"{seed.Tenant}/consumers/{seed.ConsumerId}/keys";

        (await SendAsync(HttpMethod.Post, url, Body(101)))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:scopes_too_many"));
        // 100 個通過上限檢查，停在下一道 Scope Registry 檢查。
        (await SendAsync(HttpMethod.Post, url, Body(100))).ErrorCode.Should().Be("SCOPE_NOT_FOUND");
    }

    [Theory]
    [InlineData("revoke")]
    [InlineData("suspend")]
    public async Task KeyReason_TakesAtMost1000Characters(string action)
    {
        var seed = await SeedAsync();
        var url = $"{seed.Key}/{action}";

        (await SendAsync(HttpMethod.Post, url, new { reason = Text(1001) }))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:reason_too_long"));
        (await SendAsync(HttpMethod.Post, url, new { reason = Text(1000) })).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Lock_LimitsReasonAndEvidence()
    {
        var seed = await SeedAsync();
        var url = $"/internal/keys/{seed.KeyId}/lock";
        object Body(int reason, int evidenceBytes) => new
        {
            tenantId = seed.TenantId,
            ruleId = "rule-1",
            severity = "HIGH",
            reason = Text(reason),
            detectedAt = DateTimeOffset.UtcNow,
            // {"v":"…"} 的外框佔 8 bytes。
            evidence = new { v = Text(evidenceBytes - 8) }
        };
        var system = TestTokenFactory.CreateKeyLockerToken("monitoring");

        (await SendAsync(HttpMethod.Post, url, Body(1001, 100), system))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:reason_too_long"));
        (await SendAsync(HttpMethod.Post, url, Body(1000, (16 * 1024) + 1), system))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:evidence_too_large"));
        (await SendAsync(HttpMethod.Post, url, Body(1000, 16 * 1024), system)).Status.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("ruleId")]
    [InlineData("reason")]
    [InlineData("evidence")]
    public async Task Lock_WithoutARequiredField_IsRejected(string omitted)
    {
        var seed = await SeedAsync();
        var body = new Dictionary<string, object>
        {
            ["tenantId"] = seed.TenantId,
            ["ruleId"] = "rule-1",
            ["severity"] = "HIGH",
            ["reason"] = "anomaly",
            ["detectedAt"] = DateTimeOffset.UtcNow,
            ["evidence"] = new { }
        };
        body.Remove(omitted);

        (await SendAsync(
                HttpMethod.Post, $"/internal/keys/{seed.KeyId}/lock", body,
                TestTokenFactory.CreateKeyLockerToken("monitoring")))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:required_field_missing"));
    }

    [Fact]
    public async Task ConsumerDescription_TakesAtMost1000Characters()
    {
        var seed = await SeedAsync();
        var consumers = $"{seed.Tenant}/consumers";
        var rejected = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:description_too_long");

        (await SendAsync(HttpMethod.Post, consumers, new { name = "new", description = Text(1001) }))
            .Should().Be(rejected);
        (await SendAsync(HttpMethod.Post, consumers, new { name = "new", description = Text(1000) }))
            .Status.Should().Be(HttpStatusCode.Created);
        var consumer = $"{consumers}/{seed.ConsumerId}";
        (await SendAsync(HttpMethod.Put, consumer, new { name = "renamed", description = Text(1001) }))
            .Should().Be(rejected);
        (await SendAsync(HttpMethod.Put, consumer, new { name = "renamed", description = Text(1000) }))
            .Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ConsumerName_TakesAtMost200Characters_AndAnUpdateNeedsADescription()
    {
        var seed = await SeedAsync();
        var consumers = $"{seed.Tenant}/consumers";
        var consumer = $"{consumers}/{seed.ConsumerId}";
        var rejected = (HttpStatusCode.BadRequest, "VALIDATION_ERROR:name_too_long");

        (await SendAsync(HttpMethod.Post, consumers, new { name = Text(201) })).Should().Be(rejected);
        (await SendAsync(HttpMethod.Put, consumer, new { name = Text(201), description = "" }))
            .Should().Be(rejected);
        (await SendAsync(HttpMethod.Put, consumer, new { name = "renamed" }))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:description_required"));
    }

    [Theory]
    [InlineData(201, "Notify", "PT1M", "VALIDATION_ERROR:name_too_long")]
    [InlineData(10, "Throttle", "PT1M", "VALIDATION_ERROR:action_invalid")]
    [InlineData(10, "Notify", "PT0S", "VALIDATION_ERROR:cooldown_not_positive")]
    public async Task ADetectionRule_OutsideItsLimits_IsRejected(
        int nameLength, string action, string cooldown, string errorCode)
    {
        object condition = new
        {
            metric = "REQUEST_RATE",
            window = "PT1M",
            @operator = "GT",
            threshold = new { type = "static", value = 1 }
        };
        const string rules = "/api/v1/admin/detection-rules";

        (await SendAsync(
                HttpMethod.Post, rules, new { name = Text(nameLength), condition, action, cooldown }))
            .Should().Be((HttpStatusCode.BadRequest, errorCode));
        if (nameLength > 200)
            return;

        // 更新走另一段檢查。
        var name = $"limit-{Guid.NewGuid():N}";
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreatePlatformAdminToken());
        using var created = await client.PostAsJsonAsync(
            rules, new { name, condition, action = "Notify", cooldown = "PT1M" });
        using var rule = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var ruleId = rule.RootElement.GetProperty("ruleId").GetGuid();

        (await SendAsync(HttpMethod.Put, $"{rules}/{ruleId}", new { action, cooldown }))
            .Should().Be((HttpStatusCode.BadRequest, errorCode));
        // 偵測引擎會評估所有啟用中的規則。
        using var scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().DetectionRules
            .Where(r => r.Id == ruleId).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task TenantSuspensionReason_TakesAtMost1000Characters()
    {
        var seed = await SeedAsync();
        var url = $"/api/v1/admin/tenants/{seed.TenantId}/suspend";

        (await SendAsync(HttpMethod.Post, url, new { reason = Text(1001) }))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:reason_too_long"));
        (await SendAsync(HttpMethod.Post, url, new { reason = Text(1000) })).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AlertResolution_TakesAtMost1000Characters()
    {
        var seed = await SeedAsync();
        var url = $"{seed.Tenant}/alerts/{seed.AlertId}/resolve";

        (await SendAsync(HttpMethod.Post, url, new { resolution = Text(1001) }))
            .Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:resolution_too_long"));
        (await SendAsync(HttpMethod.Post, url, new { resolution = Text(1000) }))
            .Status.Should().Be(HttpStatusCode.OK);
    }

    private async Task<(HttpStatusCode Status, string? ErrorCode)> SendAsync(
        HttpMethod method, string url, object body, string? token = null)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", token ?? TestTokenFactory.CreatePlatformAdminToken());
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (response.IsSuccessStatusCode)
            return (response.StatusCode, null);

        using var document = JsonDocument.Parse(text);

        return (response.StatusCode, document.RootElement.GetProperty("errorCode").GetString());
    }

    private async Task<Seed> SeedAsync()
    {
        var tenantId = $"limit-{Guid.NewGuid():N}";
        var consumerId = "c-" + tenantId;
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ctx.AddSeedTenant(tenantId);
        ctx.AddSeedConsumer(consumerId, tenantId);
        var key = ctx.AddSeedKey("limited", consumerId: consumerId);
        var alert = SecurityAlert.Raise(
            tenantId, Guid.NewGuid(), key.Id, Severity.High,
            new AlertDetails("REQUEST_RATE", 1, 2, TimeSpan.FromMinutes(5)), DateTimeOffset.UtcNow);
        db.SecurityAlerts.Add(alert);
        await db.SaveChangesAsync();

        return new Seed(tenantId, consumerId, key.Id, alert.Id);
    }
}
