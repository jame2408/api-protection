using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.Infrastructure.Security;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Each machine role calls its one endpoint and nothing else (api-spec.md §2.1).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class MachineRoleTests(MessagingFixture fixture)
{
    private const string Validate = "/api/internal/v1/validate-key";
    private const string Leaked = "/internal/security/leaked-keys";
    private const string Lock = "/internal/keys/{keyId}/lock";

    [Theory]
    [InlineData("KeyValidator", Validate, HttpStatusCode.OK)]
    [InlineData("KeyValidator", Leaked, HttpStatusCode.Forbidden)]
    [InlineData("KeyValidator", Lock, HttpStatusCode.Forbidden)]
    [InlineData("LeakReporter", Validate, HttpStatusCode.Forbidden)]
    [InlineData("LeakReporter", Leaked, HttpStatusCode.OK)]
    [InlineData("LeakReporter", Lock, HttpStatusCode.Forbidden)]
    [InlineData("KeyLocker", Validate, HttpStatusCode.Forbidden)]
    [InlineData("KeyLocker", Leaked, HttpStatusCode.Forbidden)]
    [InlineData("KeyLocker", Lock, HttpStatusCode.NotFound)]
    [InlineData("System", Validate, HttpStatusCode.OK)]
    [InlineData("System", Leaked, HttpStatusCode.OK)]
    [InlineData("System", Lock, HttpStatusCode.NotFound)]
    public async Task EachRole_ReachesOnlyItsEndpoint(string role, string endpoint, HttpStatusCode expected)
        => (await CallAsync(fixture.Factory, Token(role), endpoint)).Should().Be(expected);

    [Theory]
    [InlineData("KeyValidator", "GET", "/api/v1/tenants/tenant-1/consumers")]
    [InlineData("LeakReporter", "GET", "/api/v1/tenants/tenant-1/consumers")]
    [InlineData("KeyLocker", "GET", "/api/v1/tenants/tenant-1/consumers")]
    [InlineData("KeyValidator", "GET", "/api/v1/admin/tenants")]
    [InlineData("LeakReporter", "GET", "/api/v1/admin/tenants")]
    [InlineData("KeyLocker", "GET", "/api/v1/admin/tenants")]
    [InlineData("KeyValidator", "POST", "/api/v1/tenants/tenant-1/keys/00000000-0000-0000-0000-000000000001/suspend")]
    [InlineData("LeakReporter", "POST", "/api/v1/tenants/tenant-1/keys/00000000-0000-0000-0000-000000000001/suspend")]
    [InlineData("KeyLocker", "POST", "/api/v1/tenants/tenant-1/keys/00000000-0000-0000-0000-000000000001/suspend")]
    public async Task MachineRoles_AreRefusedEverywhereElse(string role, string method, string url)
    {
        using var client = Client(fixture.Factory, Token(role));
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "POST")
            request.Content = JsonContent.Create(new { reason = "x" });

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(Validate)]
    [InlineData(Leaked)]
    [InlineData(Lock)]
    public async Task WithTheLegacyRoleSwitchedOff_ASystemTokenIsUnauthorized(string endpoint)
    {
        await using var host = LegacyRefused();
        await ClearEventsAsync(host);

        (await CallAsync(host, TestTokenFactory.CreateSystemToken(), endpoint))
            .Should().Be(HttpStatusCode.Unauthorized);

        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        var row = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents
            .AsNoTracking().ToListAsync()).Should().ContainSingle().Subject;
        (row.Type, row.Reason).Should().Be(("TOKEN_REJECTED", "invalid_claims"));
    }

    [Theory]
    [InlineData("KeyValidator", Validate, HttpStatusCode.OK)]
    [InlineData("LeakReporter", Leaked, HttpStatusCode.OK)]
    [InlineData("KeyLocker", Lock, HttpStatusCode.NotFound)]
    public async Task WithTheLegacyRoleSwitchedOff_TheNewRolesStillWork(
        string role, string endpoint, HttpStatusCode expected)
    {
        await using var host = LegacyRefused();

        (await CallAsync(host, Token(role), endpoint)).Should().Be(expected);
    }

    private WebApplicationFactory<Program> LegacyRefused()
        => fixture.Factory.WithWebHostBuilder(builder => builder.UseSetting("Jwt:AcceptLegacySystemRole", "false"));

    private static async Task ClearEventsAsync(WebApplicationFactory<Program> host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SecurityEventWriter>().FlushAsync();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SecurityEvents.ExecuteDeleteAsync();
    }

    private static string Token(string role) => role switch
    {
        "KeyValidator" => TestTokenFactory.CreateKeyValidatorToken(),
        "LeakReporter" => TestTokenFactory.CreateLeakReporterToken(),
        "KeyLocker" => TestTokenFactory.CreateKeyLockerToken(),
        _ => TestTokenFactory.CreateSystemToken(),
    };

    private static HttpClient Client(WebApplicationFactory<Program> host, string token)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<HttpStatusCode> CallAsync(
        WebApplicationFactory<Program> host, string token, string endpoint)
    {
        object body = endpoint switch
        {
            Validate => new { apiKey = "NOTAREALKEY", sourceIp = "203.0.113.1", requestedScope = "orders:read", environment = "Production" },
            Leaked => new { prefix = "apk_nobody_prod" },
            _ => new
            {
                tenantId = "tenant-1",
                ruleId = "r",
                severity = "HIGH",
                reason = "r",
                detectedAt = DateTimeOffset.UnixEpoch,
                evidence = new { },
            },
        };
        using var client = Client(host, token);
        using var response = await client.PostAsJsonAsync(
            endpoint.Replace("{keyId}", "00000000-0000-0000-0000-000000000001", StringComparison.Ordinal), body);

        return response.StatusCode;
    }
}
