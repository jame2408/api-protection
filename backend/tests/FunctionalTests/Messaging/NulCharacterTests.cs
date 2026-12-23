using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>api-spec.md §2.2: PostgreSQL cannot store U+0000, so it is refused at the boundary.</summary>
[Collection(MessagingTestGroup.Name)]
public class NulCharacterTests(MessagingFixture fixture)
{
    private const string Tenant = "tenant-nul";
    private const string Nul = """\u0000""";
    private const string Id = "0b6f3c3e-3a55-4f55-9d55-0d6c4d2a7a10";

    private static readonly string StringCursor = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
        """{"at":"2026-01-01T00:00:00+00:00","id":"a\u0000"}"""));

    public static TheoryData<string, string, string?> Requests() => new()
    {
        { "GET", $"/api/v1/tenants/{Tenant}/consumers?cursor={StringCursor}", null },
        { "GET", $"/api/v1/tenants/{Tenant}/audit-logs?actor=a%00", null },
        { "GET", $"/api/v1/tenants/{Tenant}/audit-logs?action=%00", null },
        { "GET", $"/api/v1/tenants/{Tenant}/audit-logs?resourceType=%00", null },
        { "POST", "/api/v1/admin/tenants", $$"""{"name":"a{{Nul}}"}""" },
        { "POST", $"/api/v1/tenants/{Tenant}/consumers", $$"""{"name":"a","description":"{{Nul}}"}""" },
        { "POST", $"/api/v1/tenants/{Tenant}/keys/{Id}/revoke", $$"""{"reason":"{{Nul}}"}""" },
        { "POST", $"/api/v1/tenants/{Tenant}/alerts/{Id}/resolve", $$"""{"resolution":"{{Nul}}"}""" },
        {
            "POST", $"/api/v1/tenants/{Tenant}/consumers/c/keys",
            $$"""{"name":"a","environment":"Production","scopes":["{{Nul}}"],"expiresAt":"2030-01-01T00:00:00Z"}"""
        },
        {
            "POST", $"/internal/keys/{Id}/lock",
            $$"""{"tenantId":"t","ruleId":"r","severity":"High","reason":"x","detectedAt":"2026-01-01T00:00:00Z","evidence":{"k":"{{Nul}}"} }"""
        },
        { "POST", "/internal/security/leaked-keys", $$"""{"prefix":"{{Nul}}"}""" },
        { "POST", "/api/internal/v1/validate-key", $$"""{"apiKey":"k","sourceIp":"1.2.3.4","requestedScope":"{{Nul}}"}""" },
    };

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Nul_IsAValidationError(string method, string url, string? body)
    {
        var token = url.StartsWith("/internal", StringComparison.Ordinal)
            || url.StartsWith("/api/internal", StringComparison.Ordinal)
                ? TestTokenFactory.CreateSystemToken()
                : TestTokenFactory.CreatePlatformAdminToken();

        using var response = await SendAsync(method, url, body, token);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("errorCode").GetString().Should().StartWith("VALIDATION_ERROR");
    }

    /// <summary>PostgreSQL stores every other control character, so none of them needs refusing.</summary>
    [Theory]
    [InlineData("%01")]
    [InlineData("%08")]
    [InlineData("%0A")]
    [InlineData("%1F")]
    [InlineData("%7F")]
    public async Task OtherControlCharacters_AreOrdinaryInput(string encoded)
    {
        var cursor = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $$"""{"at":"2026-01-01T00:00:00+00:00","id":"a\u00{{encoded[1..]}}"}"""));
        var token = TestTokenFactory.CreatePlatformAdminToken();

        using var query = await SendAsync(
            "GET", $"/api/v1/tenants/{Tenant}/audit-logs?actor={encoded}", null, token);
        using var paged = await SendAsync(
            "GET", $"/api/v1/tenants/{Tenant}/consumers?cursor={cursor}", null, token);

        ((int)query.StatusCode).Should().BeLessThan(500);
        ((int)paged.StatusCode).Should().BeLessThan(500);
    }

    /// <summary>A backslash followed by "u0000" is six ordinary characters.</summary>
    [Fact]
    public async Task EscapedBackslashBeforeU0000_IsOrdinaryText()
    {
        using var response = await SendAsync(
            "POST", "/api/v1/admin/tenants", $$"""{"name":"literal \\u0000 {{Guid.NewGuid():N}}"}""",
            TestTokenFactory.CreatePlatformAdminToken());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task<HttpResponseMessage> SendAsync(string method, string url, string? body, string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        return await client.SendAsync(request);
    }
}
