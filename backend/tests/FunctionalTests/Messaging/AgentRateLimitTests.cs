using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using ApiKeyManagement.Api.Middleware;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>The allowances of an AI agent, apart from its user's (ADR-062 §5).</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class AgentRateLimitTests(MessagingFixture fixture)
{
    private const string Read = "/api/v1/scopes";
    private const string OtherAgent = "another-assistant";

    // 限速在授權之前：金鑰不存在也照扣額度。
    private const string Heavy = "/api/v1/tenants/tenant-1/keys/11111111-1111-1111-1111-111111111111/rotate";

    private readonly string _user = $"agent-rl-{Guid.NewGuid():N}";

    [Theory]
    [InlineData(null, null, 60, 10)]
    [InlineData("65", "3", 65, 3)]
    public async Task TheAllowances_AreSixtyAndTen_UnlessConfigured(
        string? requests, string? heavy, int expectedRequests, int expectedHeavy)
    {
        await using var host = Host(requests, heavy);
        using var client = Client(host, Agent());
        using var other = Client(host, Agent(sub: _user + "-other"));

        var costly = await SendAsync(client, HttpMethod.Post, Heavy, expectedHeavy + 1);
        var reads = await SendAsync(other, HttpMethod.Get, Read, expectedRequests + 5);

        costly.Take(expectedHeavy).Should().NotContain(HttpStatusCode.TooManyRequests);
        costly.Last().Should().Be(HttpStatusCode.TooManyRequests);
        reads.Take(expectedRequests).Should().AllBeEquivalentTo(HttpStatusCode.OK);
        reads.Should().Contain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task EachUserAndAgent_HaveAnAllowanceOfTheirOwn()
    {
        await using var host = Host(requests: "5", heavy: null);
        using var agent = Client(host, Agent());
        await SendAsync(agent, HttpMethod.Get, Read, 10);

        using var person = Client(host, Token(TestTokenFactory.HumanClient, _user));
        using var otherAgent = Client(host, Token(OtherAgent, _user));
        using var otherUser = Client(host, Agent(sub: _user + "-other"));

        (await SendAsync(person, HttpMethod.Get, Read, 20)).Should().AllBeEquivalentTo(HttpStatusCode.OK);
        (await SendAsync(otherAgent, HttpMethod.Get, Read, 5)).Should().AllBeEquivalentTo(HttpStatusCode.OK);
        (await SendAsync(otherUser, HttpMethod.Get, Read, 5)).Should().AllBeEquivalentTo(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CostlyOperations_OfTwoAgentsOfOneUser_AreCountedApart()
    {
        await using var host = Host(requests: null, heavy: "2");
        using var first = Client(host, Agent());
        using var second = Client(host, Token(OtherAgent, _user));
        (await SendAsync(first, HttpMethod.Post, Heavy, 3)).Last().Should().Be(HttpStatusCode.TooManyRequests);

        var statuses = await SendAsync(second, HttpMethod.Post, Heavy, 2);

        statuses.Should().NotContain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task RefusalsOfAnAgent_AreCountedAsItsOwnKinds()
    {
        var kinds = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
        await using var host = Host(requests: "5", heavy: "2");
        using var client = Client(host, Agent());
        await SendAsync(client, HttpMethod.Post, Heavy, 3);
        await SendAsync(client, HttpMethod.Get, Read, 10);

        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, listening) =>
            {
                if (instrument.Meter.Name == ManagementRateLimiting.MeterName
                    && instrument.Meter.Scope == host.Services.GetRequiredService<IMeterFactory>())
                {
                    listening.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>(
            (_, value, tags, _) => kinds[(string)tags[0].Value!] = value);
        listener.Start();
        listener.RecordObservableInstruments();

        kinds.Keys.Should().BeEquivalentTo("user", "heavy", "anonymous", "agent", "agent_heavy");
        kinds["agent"].Should().BePositive();
        kinds["agent_heavy"].Should().Be(1);
        kinds["user"].Should().Be(0);
    }

    private string Agent(string? sub = null) => Token(TestTokenFactory.AgentClient, sub ?? _user);

    private static string Token(string client, string sub) => TestTokenFactory.CreateTokenWith(
        "TenantAdmin", new Dictionary<string, object> { ["client_id"] = client }, sub);

    private WebApplicationFactory<Program> Host(string? requests, string? heavy)
        => fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:AgentClients:0", TestTokenFactory.AgentClient);
            builder.UseSetting("Jwt:AgentClients:1", OtherAgent);
            builder.UseSetting("Jwt:HumanClients:0", TestTokenFactory.HumanClient);
            builder.UseSetting("ManagementRateLimit:Enabled", "true");
            if (requests is not null)
                builder.UseSetting("ManagementRateLimit:AgentRequestsPerMinute", requests);
            if (heavy is not null)
                builder.UseSetting("ManagementRateLimit:AgentHeavyOperationsPerMinute", heavy);
        });

    private static HttpClient Client(WebApplicationFactory<Program> host, string token)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    private static async Task<List<HttpStatusCode>> SendAsync(
        HttpClient client, HttpMethod method, string url, int times)
    {
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < times; i++)
        {
            using var request = new HttpRequestMessage(method, url)
            {
                Content = method == HttpMethod.Post ? new StringContent("{}", new MediaTypeHeaderValue("application/json")) : null,
            };
            using var response = await client.SendAsync(request);
            statuses.Add(response.StatusCode);
        }

        return statuses;
    }
}
