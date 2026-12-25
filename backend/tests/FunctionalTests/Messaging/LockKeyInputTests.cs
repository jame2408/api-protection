using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ApiKeyManagement.KeyLifecycle.LockKey;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>api-spec.md §3.2.10: the request is checked before the key is looked up.</summary>
[Collection(MessagingTestGroup.Name)]
public class LockKeyInputTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData(null, 8)]
    [InlineData("  ", 8)]
    [InlineData("tenant-A", 201)]
    public async Task UnusableInput_IsRejectedBeforeTheKeyIsLookedUp(string? tenantId, int ruleIdLength)
    {
        using var response = await LockAsync(tenantId, new string('r', ruleIdLength));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("errorCode").GetString().Should().StartWith("VALIDATION_ERROR");
    }

    [Fact]
    public async Task RuleIdAtTheLimit_ReachesTheKeyLookup()
    {
        using var response = await LockAsync("tenant-A", new string('r', 200));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<HttpResponseMessage> LockAsync(string? tenantId, string ruleId)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateKeyLockerToken());

        var route = LockKeyEndpoint.Route.Replace("{keyId}", Guid.NewGuid().ToString(), StringComparison.Ordinal);

        return await client.PostAsJsonAsync(route, new
        {
            tenantId,
            ruleId,
            severity = "High",
            reason = "reason",
            detectedAt = DateTimeOffset.UtcNow,
            evidence = new { },
        });
    }
}
