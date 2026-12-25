using System.Net;
using System.Net.Http.Headers;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>ADR-036: a host that starts while the IdP cannot be reached has no key to verify a token with.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class OidcColdStartTests(MessagingFixture fixture) : IAsyncLifetime
{
    private const string Scopes = "/api/v1/scopes";

    private FakeIdentityProvider _idp = null!;

    public async Task InitializeAsync() => _idp = await FakeIdentityProvider.StartAsync();

    public async Task DisposeAsync() => await _idp.DisposeAsync();

    [Fact]
    public async Task WhileTheIdpIsDown_TheHostIsAliveButNotReady_AndTokensGet503WithoutErrorLogs()
    {
        _idp.Available = false;
        var log = new CapturingLoggerProvider();
        await using var factory = OidcHost(log);
        using var client = factory.CreateClient();

        (await client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
        for (var i = 0; i < 3; i++)
        {
            using var response = await SendAsync(client, _idp.Sign(_idp.Claims()));

            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter.Should().NotBeNull();
            (await response.Content.ReadAsStringAsync()).Should().Contain("SERVICE_UNAVAILABLE");
        }

        log.Entries.Should().NotContain(e => e.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task OnceTheKeysArrive_TheHostIsReady_AndStaysReadyWhenTheIdpLeavesAgain()
    {
        _idp.Available = false;
        await using var factory = OidcHost();
        using var client = factory.CreateClient();
        (await client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        _idp.Available = true;
        await Eventually.UntilAsync(
            async () => (await client.GetAsync("/health/ready")).StatusCode == HttpStatusCode.OK,
            "the keys are fetched again after a backoff");
        _idp.Available = false;

        (await client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
        using var response = await SendAsync(client, _idp.Sign(_idp.Claims()));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Scopes);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client.SendAsync(request);
    }

    private WebApplicationFactory<Program> OidcHost(ILoggerProvider? log = null)
        => fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:SigningKey", "");
            builder.UseSetting("Jwt:Authority", _idp.Issuer);
            builder.UseSetting("Jwt:Audience", FakeIdentityProvider.Audience);
            if (log is not null)
                builder.ConfigureLogging(logging => logging.AddProvider(log));
        });
}
