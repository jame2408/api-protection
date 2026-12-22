using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Persistence;
using ApiKeyManagement.TestInfrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Bad input is the caller's error: 400 VALIDATION_ERROR envelope, never 500.</summary>
[Collection(MessagingTestGroup.Name)]
public class BadRequestTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData("{not json")]
    [InlineData("""{"expiresAt":"not-a-date","name":1}""")]
    public async Task UnreadableBody_IsAValidationError(string body)
    {
        var (tenantId, consumerId, _) = await SeedAsync();

        var response = await SendAsync(
            HttpMethod.Post, $"/api/v1/tenants/{tenantId}/consumers/{consumerId}/keys", body);

        response.Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR"));
    }

    [Fact]
    public async Task EmptyObject_NeverFailsTheServer()
    {
        var (tenantId, consumerId, keyId) = await SeedAsync();
        var tenant = $"/api/v1/tenants/{tenantId}";
        (HttpMethod Method, string Url)[] endpoints =
        [
            (HttpMethod.Post, "/api/v1/admin/tenants"),
            (HttpMethod.Post, $"/api/v1/admin/tenants/{tenantId}/suspend"),
            (HttpMethod.Post, $"{tenant}/consumers"),
            (HttpMethod.Put, $"{tenant}/consumers/{consumerId}"),
            (HttpMethod.Post, $"{tenant}/consumers/{consumerId}/keys"),
            (HttpMethod.Post, $"{tenant}/keys/{keyId}/revoke"),
            (HttpMethod.Post, $"{tenant}/keys/{keyId}/suspend"),
            (HttpMethod.Put, $"{tenant}/keys/{keyId}/policy/ip-allowlist"),
            (HttpMethod.Put, $"{tenant}/keys/{keyId}/policy/rate-limit"),
            (HttpMethod.Post, $"{tenant}/audit-logs/export"),
            (HttpMethod.Post, "/api/v1/admin/detection-rules"),
            (HttpMethod.Put, $"/api/v1/admin/detection-rules/{Guid.NewGuid()}"),
            (HttpMethod.Post, $"/api/v1/admin/detection-rules/{Guid.NewGuid()}/toggle"),
            (HttpMethod.Post, $"{tenant}/alerts/{Guid.NewGuid()}/resolve"),
            (HttpMethod.Post, "/internal/security/leaked-keys"),
            (HttpMethod.Post, $"/internal/keys/{keyId}/lock"),
            (HttpMethod.Post, "/api/internal/v1/validate-key"),
        ];

        var failures = new List<string>();
        foreach (var (method, url) in endpoints)
        {
            var (status, errorCode) = await SendAsync(method, url, "{}");
            if ((int)status >= 500)
                failures.Add($"{method} {url}: {(int)status} {errorCode}");
        }

        failures.Should().BeEmpty();
    }

    [Theory]
    [InlineData("24h")]
    [InlineData("PT0S")]
    [InlineData("-PT1H")]
    [InlineData("P999999999D")]
    [InlineData("P366D")]
    public async Task Rotate_WithAnUnusableGracePeriod_IsAValidationError(string gracePeriod)
    {
        var (tenantId, _, keyId) = await SeedAsync();

        var response = await SendAsync(
            HttpMethod.Post, $"/api/v1/tenants/{tenantId}/keys/{keyId}/rotate",
            JsonSerializer.Serialize(new { gracePeriod }));

        response.Should().Be((HttpStatusCode.BadRequest, "VALIDATION_ERROR:grace_period_invalid"));
    }

    private async Task<(HttpStatusCode Status, string? ErrorCode)> SendAsync(
        HttpMethod method, string url, string body)
    {
        using var client = fixture.Factory.CreateClient();
        // 內部端點只收 System；其餘用不受租戶限制的 PlatformAdmin。
        var isInternal = url.Contains("internal", StringComparison.Ordinal);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            isInternal ? TestTokenFactory.CreateSystemToken() : TestTokenFactory.CreatePlatformAdminToken());
        using var request = new HttpRequestMessage(method, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        string? errorCode = null;
        if (content.StartsWith('{'))
        {
            using var document = JsonDocument.Parse(content);
            if (document.RootElement.TryGetProperty("errorCode", out var code))
                errorCode = code.GetString();
        }

        return (response.StatusCode, errorCode);
    }

    private async Task<(string TenantId, string ConsumerId, Guid KeyId)> SeedAsync()
    {
        var tenantId = $"tenant-{Guid.NewGuid():N}";
        var consumerId = "c-" + tenantId;
        using var scope = fixture.Factory.Services.CreateScope();
        var ctx = new FunctionalTestContext { ServiceScope = scope, CurrentTenantId = tenantId };
        ctx.AddSeedTenant(tenantId);
        ctx.AddSeedConsumer(consumerId, tenantId);
        var key = ctx.AddSeedKey("seeded", consumerId: consumerId);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        return (tenantId, consumerId, key.Id);
    }
}
