using System.Net;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>ADR-034 §3: anonymous probes; readiness follows the database only.</summary>
[Collection(MessagingTestGroup.Name)]
public class HealthEndpointTests(MessagingFixture fixture)
{
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2";

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Probe_WithoutAToken_IsHealthy(string url)
    {
        using var client = fixture.Factory.CreateClient();

        var response = await client.GetAsync(url);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Healthy");
    }

    [Fact]
    public async Task WithoutTheDatabase_OnlyReadinessFails_AndSaysNothingMore()
    {
        using var factory = fixture.Factory.WithWebHostBuilder(
            builder => builder.UseSetting("ConnectionStrings:Default", UnreachableDatabase));
        using var client = factory.CreateClient();

        var ready = await client.GetAsync("/health/ready");
        var live = await client.GetAsync("/health/live");

        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync()).Should().Be("Unhealthy");
        live.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task WithoutRabbitMqAndRedis_TheServiceStaysReady()
    {
        using var factory = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RabbitMq:Host", "amqp://guest:guest@127.0.0.1:1/");
            builder.UseSetting("Redis:ConnectionString", "127.0.0.1:1,abortConnect=false,connectTimeout=500");
        });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
