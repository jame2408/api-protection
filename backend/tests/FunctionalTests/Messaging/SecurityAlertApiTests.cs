using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Listing and handling security event alerts (api-spec.md §3.9).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class SecurityAlertApiTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Url = "/api/v1/admin/security-alerts";

    private static readonly DateTimeOffset Start = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public Task InitializeAsync() => ClearAsync();

    public Task DisposeAsync() => ClearAsync();

    [Fact]
    public async Task Alerts_AreListedNewestFirstWithEveryField()
    {
        var older = await SeedAsync("KEY_GUESSING", "203.0.113.5", minutes: 0);
        var newer = await SeedAsync("CROSS_TENANT_ATTEMPT", string.Empty, minutes: 1, tenantId: "tenant-a");

        var body = await GetAsync(Url);

        body["pagination"]!["totalCount"]!.GetValue<int>().Should().Be(2);
        body["data"]!.AsArray().Select(a => a!["alertId"]!.GetValue<Guid>()).Should().Equal(newer, older);
        var first = body["data"]![0]!.AsObject();
        first["target"].Should().BeNull();
        first["targetKind"]!.GetValue<string>().Should().Be("Subject");
        first["tenantId"]!.GetValue<string>().Should().Be("tenant-a");
        var second = body["data"]![1]!.AsObject();
        second.Select(p => p.Key).Should().Equal(
            "alertId", "type", "severity", "status", "targetKind", "target", "tenantId", "count", "threshold",
            "windowMinutes", "firstSeenAt", "lastSeenAt", "raisedAt", "lastNotifiedAt", "acknowledgedBy",
            "acknowledgedAt", "resolvedBy", "resolvedAt", "resolution");
        (second["type"]!.GetValue<string>(), second["severity"]!.GetValue<string>(),
                second["status"]!.GetValue<string>(), second["targetKind"]!.GetValue<string>(),
                second["target"]!.GetValue<string>(), second["count"]!.GetValue<long>(),
                second["threshold"]!.GetValue<int>(), second["windowMinutes"]!.GetValue<int>())
            .Should().Be(("KEY_GUESSING", "High", "Open", "SourceIp", "203.0.113.5", 70L, 50, 5));
    }

    [Fact]
    public async Task Alerts_AreFilteredAndPaged()
    {
        await SeedAsync("KEY_GUESSING", "192.0.2.1", minutes: 0);
        var guessing = await SeedAsync("KEY_GUESSING", "192.0.2.2", minutes: 1);
        var forgery = await SeedAsync("TOKEN_FORGERY", "192.0.2.3", minutes: 2);
        await PostAsync($"{Url}/{forgery}/acknowledge", null);

        var first = await GetAsync($"{Url}?pageSize=1&type=KEY_GUESSING&status=Open");
        var cursor = first["pagination"]!["nextCursor"]!.GetValue<string>();
        var second = await GetAsync($"{Url}?pageSize=1&type=KEY_GUESSING&status=Open&cursor={cursor}");
        var acknowledged = await GetAsync($"{Url}?status=Acknowledged");

        first["data"]![0]!["alertId"]!.GetValue<Guid>().Should().Be(guessing);
        first["pagination"]!["totalCount"]!.GetValue<int>().Should().Be(2);
        second["data"]![0]!["target"]!.GetValue<string>().Should().Be("192.0.2.1");
        second["pagination"]!["hasMore"]!.GetValue<bool>().Should().BeFalse();
        acknowledged["data"]!.AsArray().Should().ContainSingle()
            .Which!["alertId"]!.GetValue<Guid>().Should().Be(forgery);
    }

    [Theory]
    [InlineData("?type=NOPE")]
    [InlineData("?status=Nope")]
    [InlineData("?pageSize=0")]
    [InlineData("?cursor=nope")]
    public async Task AnUnusableQuery_IsRejected(string query)
    {
        using var response = await SendAsync(HttpMethod.Get, Url + query, TestTokenFactory.CreatePlatformAdminToken());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AnAlert_IsAcknowledgedAndThenResolvedByNamedAdministrators()
    {
        var alert = await SeedAsync("KEY_GUESSING", "203.0.113.5");

        var acknowledged = await PostAsync(
            $"{Url}/{alert}/acknowledge", null, TestTokenFactory.CreateSecurityAdminToken("first"));
        var resolved = await PostAsync(
            $"{Url}/{alert}/resolve", new { resolution = " blocked at the edge " },
            TestTokenFactory.CreatePlatformAdminToken("second"));

        acknowledged["status"]!.GetValue<string>().Should().Be("Acknowledged");
        acknowledged["acknowledgedBy"]!.GetValue<string>().Should().Be("first");
        acknowledged["acknowledgedAt"].Should().NotBeNull();
        resolved["status"]!.GetValue<string>().Should().Be("Resolved");
        resolved["resolvedBy"]!.GetValue<string>().Should().Be("second");
        resolved["resolvedAt"].Should().NotBeNull();
        resolved["resolution"]!.GetValue<string>().Should().Be("blocked at the edge");
        resolved["acknowledgedBy"]!.GetValue<string>().Should().Be("first");
    }

    [Theory]
    [InlineData("acknowledge", null, "Acknowledged", 409, "INVALID_STATE_TRANSITION")]
    [InlineData("acknowledge", null, "Resolved", 409, "INVALID_STATE_TRANSITION")]
    [InlineData("resolve", "done", "Resolved", 409, "INVALID_STATE_TRANSITION")]
    [InlineData("resolve", "", "Open", 400, "VALIDATION_ERROR:resolution_required")]
    [InlineData("resolve", "long", "Open", 400, "VALIDATION_ERROR:resolution_too_long")]
    public async Task AnImpossibleChange_IsRefused(
        string action, string? resolution, string status, int expected, string code)
    {
        var alert = await SeedAsync("KEY_GUESSING", "203.0.113.5");
        if (status == "Acknowledged")
            await PostAsync($"{Url}/{alert}/acknowledge", null);
        if (status == "Resolved")
            await PostAsync($"{Url}/{alert}/resolve", new { resolution = "earlier" });
        var body = resolution is null
            ? null
            : new { resolution = resolution == "long" ? new string('a', 1001) : resolution };

        using var response = await SendAsync(
            HttpMethod.Post, $"{Url}/{alert}/{action}", TestTokenFactory.CreateSecurityAdminToken(), body);

        ((int)response.StatusCode).Should().Be(expected);
        (await response.Content.ReadFromJsonAsync<JsonObject>())!["errorCode"]!.GetValue<string>().Should().Be(code);
    }

    [Theory]
    [InlineData("acknowledge")]
    [InlineData("resolve")]
    public async Task AnUnknownAlert_IsNotFound(string action)
    {
        using var response = await SendAsync(
            HttpMethod.Post, $"{Url}/{Guid.NewGuid()}/{action}", TestTokenFactory.CreateSecurityAdminToken(),
            new { resolution = "done" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("TenantAdmin")]
    [InlineData("Consumer")]
    [InlineData("System")]
    public async Task OtherRoles_CanNeitherReadNorHandle(string role)
    {
        var token = role switch
        {
            "TenantAdmin" => TestTokenFactory.CreateTenantAdminToken(),
            "Consumer" => TestTokenFactory.CreateConsumerToken(),
            _ => TestTokenFactory.CreateSystemToken(),
        };
        var alert = await SeedAsync("KEY_GUESSING", "203.0.113.5");

        using var list = await SendAsync(HttpMethod.Get, Url, token);
        using var acknowledge = await SendAsync(HttpMethod.Post, $"{Url}/{alert}/acknowledge", token);
        using var resolve = await SendAsync(
            HttpMethod.Post, $"{Url}/{alert}/resolve", token, new { resolution = "done" });

        new[] { list, acknowledge, resolve }
            .Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Forbidden);
    }

    private async Task<Guid> SeedAsync(string type, string target, int minutes = 0, string? tenantId = null)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var at = Start.AddMinutes(minutes);
        var alert = SecurityEventAlert.Raise(
            new SecurityAlertRule(type, true, 50, 5),
            new TargetActivity(target, 30, 40, 70, at.AddMinutes(-1), at, tenantId),
            at, at);
        db.SecurityEventAlerts.Add(alert);
        await db.SaveChangesAsync();

        return alert.Id;
    }

    private async Task<JsonObject> GetAsync(string url)
    {
        using var response = await SendAsync(HttpMethod.Get, url, TestTokenFactory.CreateSecurityAdminToken());
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<JsonObject> PostAsync(string url, object? body, string? token = null)
    {
        using var response = await SendAsync(
            HttpMethod.Post, url, token ?? TestTokenFactory.CreatePlatformAdminToken(), body);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string url, string token, object? body = null)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        return await client.SendAsync(request);
    }

    private async Task ClearAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEventAlerts.ExecuteDeleteAsync();
    }
}
