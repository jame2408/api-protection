using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Who may tune the security event alerts, and what is accepted (api-spec.md §3.9).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class SecurityAlertSettingsTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Url = "/api/v1/admin/security-alert-settings";

    public async Task InitializeAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityAlertSettings.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => InitializeAsync();

    [Fact]
    public async Task Defaults_AreInEffectUntilSaved()
    {
        var settings = await GetAsync(TestTokenFactory.CreateSecurityAdminToken());

        settings["cooldownMinutes"]!.GetValue<int>().Should().Be(60);
        settings["version"]!.GetValue<string>().Should().Be("0");
        settings["updatedAt"].Should().BeNull();
        settings["updatedBy"].Should().BeNull();
        settings["rules"]!.AsArray()
            .Select(r => (
                r!["type"]!.GetValue<string>(), r["enabled"]!.GetValue<bool>(), r["threshold"]!.GetValue<int>(),
                r["windowMinutes"]!.GetValue<int>()))
            .Should().Equal(
                ("KEY_GUESSING", true, 50, 5), ("TOKEN_FORGERY", true, 20, 5),
                ("CROSS_TENANT_ATTEMPT", true, 1, 5), ("REVOKED_KEY_USED", true, 10, 60),
                ("REVOKED_TOKEN_USED", true, 3, 60));
    }

    // 滾動升級期間，舊版副本儲存的設定沒有新類型。
    [Fact]
    public async Task RulesSavedWithoutAType_AreCompletedWithItsDefaults()
    {
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var rules = """[{"type":"KEY_GUESSING","enabled":false,"threshold":9,"windowMinutes":5}]""";
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "SecurityAlertSettings" ("Id", "CooldownMinutes", "Rules")
                 VALUES ('platform', 30, {rules}::jsonb)
                 """);
        }

        var platform = TestTokenFactory.CreatePlatformAdminToken();
        var read = await GetAsync(platform);

        read["rules"]!.AsArray()
            .Select(r => (r!["type"]!.GetValue<string>(), r["enabled"]!.GetValue<bool>(), r["threshold"]!.GetValue<int>()))
            .Should().Equal(
                ("KEY_GUESSING", false, 9), ("TOKEN_FORGERY", true, 20), ("CROSS_TENANT_ATTEMPT", true, 1),
                ("REVOKED_KEY_USED", true, 10), ("REVOKED_TOKEN_USED", true, 3));
        using var saved = await PutAsync(read, platform);
        saved.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ASavedChange_IsReadBack_AndAStaleVersionIsRejected()
    {
        var platform = TestTokenFactory.CreatePlatformAdminToken("root");
        var body = await GetAsync(platform);
        body["cooldownMinutes"] = 15;
        body["rules"]![0]!["enabled"] = false;

        using var saved = await PutAsync(body, platform);
        using var stale = await PutAsync(body, platform);

        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        var read = await GetAsync(platform);
        read["cooldownMinutes"]!.GetValue<int>().Should().Be(15);
        read["rules"]![0]!["enabled"]!.GetValue<bool>().Should().BeFalse();
        read["updatedBy"]!.GetValue<string>().Should().Be("root");
        read["version"]!.GetValue<string>().Should().NotBe("0");
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodeAsync(stale)).Should().Be("CONFLICT");
    }

    [Fact]
    public async Task AnUnchangedSave_WritesNothing()
    {
        var platform = TestTokenFactory.CreatePlatformAdminToken();
        var body = await GetAsync(platform);
        var rules = body["rules"]!.AsArray();
        var first = rules[0]!.DeepClone();
        rules.RemoveAt(0);
        rules.Add(first);

        using var saved = await PutAsync(body, platform);

        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetAsync(platform))["version"]!.GetValue<string>().Should().Be("0");
    }

    [Theory]
    [InlineData("cooldownMinutes", 4)]
    [InlineData("cooldownMinutes", 1441)]
    [InlineData("cooldownMinutes", null)]
    [InlineData("threshold", 0)]
    [InlineData("threshold", 100001)]
    [InlineData("threshold", null)]
    [InlineData("windowMinutes", 0)]
    [InlineData("windowMinutes", 1441)]
    [InlineData("windowMinutes", null)]
    [InlineData("enabled", null)]
    [InlineData("type", null)]
    [InlineData("rules", null)]
    [InlineData("version", null)]
    [InlineData("duplicate", null)]
    [InlineData("missing", null)]
    [InlineData("unknown", null)]
    [InlineData("nullRule", null)]
    public async Task AnUnusableReplacement_IsRejected(string member, int? value)
    {
        var platform = TestTokenFactory.CreatePlatformAdminToken();
        var body = await GetAsync(platform);
        var rules = body["rules"]!.AsArray();
        switch (member)
        {
            case "cooldownMinutes" or "rules" or "version":
                body[member] = value;
                break;
            case "duplicate":
                rules[1] = rules[0]!.DeepClone();
                break;
            case "missing":
                rules.RemoveAt(3);
                break;
            case "unknown":
                rules[0]!["type"] = "NOPE";
                break;
            case "nullRule":
                rules[0] = null;
                break;
            default:
                rules[0]![member] = value;
                break;
        }

        using var response = await PutAsync(body, platform);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CodeAsync(response)).Should().Be("VALIDATION_ERROR:settings_invalid");
    }

    [Theory]
    [InlineData("TenantAdmin")]
    [InlineData("Consumer")]
    [InlineData("System")]
    public async Task OtherRoles_CanNeitherReadNorChange(string role)
    {
        using var read = await SendAsync(HttpMethod.Get, Token(role), null);
        using var write = await SendAsync(HttpMethod.Put, Token(role), new JsonObject());

        read.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        write.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SecurityAdmin_CannotChange()
    {
        var security = TestTokenFactory.CreateSecurityAdminToken();

        using var response = await PutAsync(await GetAsync(security), security);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static string Token(string role) => role switch
    {
        "TenantAdmin" => TestTokenFactory.CreateTenantAdminToken(),
        "Consumer" => TestTokenFactory.CreateConsumerToken(),
        _ => TestTokenFactory.CreateSystemToken(),
    };

    private async Task<JsonObject> GetAsync(string token)
    {
        using var response = await SendAsync(HttpMethod.Get, token, null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    // updatedAt、updatedBy 是查詢回應才有的欄位，不在請求本文的文件裡。
    private Task<HttpResponseMessage> PutAsync(JsonObject body, string token)
    {
        var request = body.DeepClone().AsObject();
        request.Remove("updatedAt");
        request.Remove("updatedBy");

        return SendAsync(HttpMethod.Put, token, request);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string token, JsonObject? body)
    {
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var request = new HttpRequestMessage(method, Url);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        return await client.SendAsync(request);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<JsonObject>())!["errorCode"]?.GetValue<string>();
}
