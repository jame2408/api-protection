using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiKeyManagement.KeyLifecycle.ValidateKey;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>In the real pipeline the endpoint is known before anything else runs, however the path is written.</summary>
[Collection(MessagingTestGroup.Name)]
public class ValidationLoadSheddingRoutingTests(MessagingFixture fixture)
{
    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public async Task ValidationsBeyondTheLimit_AreRefused(string suffix)
    {
        await using var factory = fixture.Factory.WithWebHostBuilder(
            builder => builder.UseSetting("ValidationLoad:MaxConcurrentRequests", "1"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenFactory.CreateKeyValidatorToken());

        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => client.PostAsJsonAsync(
            ValidateKeyEndpoint.Route + suffix,
            new { apiKey = "unknown", sourceIp = "10.0.0.1", requestedScope = "orders:read", environment = "Production" })));

        responses.Select(r => r.StatusCode).Distinct()
            .Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable]);
    }
}
