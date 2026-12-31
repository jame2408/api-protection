using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.TestInfrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>Accepted System tokens stay visible, so operators know when the role can be switched off.</summary>
[Collection(MessagingTestGroup.Name)]
public sealed class LegacySystemRoleTests(MessagingFixture fixture)
{
    private const string Instrument = "apikeymgmt.auth.legacy_system_role";

    [Fact]
    public async Task EveryAcceptedCallIsCounted_AndEachCallerIsNamedOnce()
    {
        var log = new CapturingLoggerProvider();
        await using var host = Host(log);
        using var client = host.CreateClient();

        await CallAsync(client, TestTokenFactory.CreateSystemToken("old-gateway"));
        await CallAsync(client, TestTokenFactory.CreateSystemToken("old-gateway"));
        await CallAsync(client, TestTokenFactory.CreateSystemToken("old-scanner"));
        await CallAsync(client, TestTokenFactory.CreateKeyValidatorToken("new-gateway"));

        Count(host).Should().Be(3);
        Warnings(log).Should().HaveCount(2);
        Warnings(log).Should().ContainSingle(m => m.Contains("old-gateway", StringComparison.Ordinal));
        Warnings(log).Should().ContainSingle(m => m.Contains("old-scanner", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoMoreThan100CallersAreNamed()
    {
        var log = new CapturingLoggerProvider();
        await using var host = Host(log);
        using var client = host.CreateClient();

        for (var i = 0; i < 101; i++)
            await CallAsync(client, TestTokenFactory.CreateSystemToken($"caller-{i}"));

        Warnings(log).Should().HaveCount(100);
        Count(host).Should().Be(101);
    }

    private WebApplicationFactory<Program> Host(CapturingLoggerProvider log)
        => fixture.Factory.WithWebHostBuilder(builder => builder
            .ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(log)));

    private static IEnumerable<string> Warnings(CapturingLoggerProvider log)
        => log.Entries
            .Where(e => e.Level == LogLevel.Warning
                        && e.Message.Contains("legacy System role", StringComparison.Ordinal))
            .Select(e => e.Message);

    // 同一行程有多個 host：只聽這一個的 meter。
    private static long Count(WebApplicationFactory<Program> host)
    {
        var factory = host.Services.GetRequiredService<IMeterFactory>();
        long? observed = null;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, subscriber) =>
        {
            if (instrument.Name == Instrument && ReferenceEquals(instrument.Meter.Scope, factory))
                subscriber.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => observed = value);
        listener.Start();
        listener.RecordObservableInstruments();

        return observed ?? throw new InvalidOperationException($"{Instrument} is not published.");
    }

    private static async Task CallAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/internal/v1/validate-key")
        {
            Content = JsonContent.Create(
                new { apiKey = "NOTAREALKEY", sourceIp = "203.0.113.1", requestedScope = "orders:read", environment = "Production" }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
