using System.Collections.Concurrent;
using System.Text;
using ApiKeyManagement.FunctionalTests.Infrastructure;
using ApiKeyManagement.Infrastructure.Notifications;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Metrics;

namespace ApiKeyManagement.FunctionalTests.Messaging;

/// <summary>What an OTLP receiver gets from the running host.</summary>
[Collection(MessagingTestGroup.Name)]
public class MetricsExportTests(MessagingFixture fixture)
{
    private static readonly string[] Expected =
    [
        "apikeymgmt.validation.shed", "apikeymgmt.security_events.dropped", "apikeymgmt.notifications.failed",
        "http.server.request.duration", "db.client.", "dotnet.gc.", "apikeymgmt.auth.legacy_system_role",
        "apikeymgmt.outbox.oldest_unsent_age", "apikeymgmt.outbox.abandoned",
        "apikeymgmt.validation_telemetry.dropped",
    ];

    [Fact]
    public async Task ConfiguredEndpoint_ReceivesTheMetricsTheHandbookTellsOperatorsToWatch()
    {
        var received = new ConcurrentQueue<string>();
        await using var receiver = await StartReceiverAsync(received);
        await using var host = fixture.Factory.WithWebHostBuilder(builder => builder
            .UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", receiver.Urls.Single())
            .UseSetting("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf")
            .UseSetting("OTEL_METRIC_EXPORT_INTERVAL", "200")
            // 測試 host 把通知換成替身；這裡要看的是真的 webhook 元件。
            .ConfigureTestServices(services => services.RemoveAll<INotificationSender>().AddNotifications(
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Notifications:WebhookUrl"] = "http://127.0.0.1:1/hook",
                }).Build())));
        using var client = host.CreateClient();
        await client.GetAsync("/health/ready");

        // 都還沒發生過：0 值也要送出，告警規則才看得到第一次增加。
        foreach (var name in Expected)
        {
            await Eventually.UntilAsync(
                () => Task.FromResult(received.Any(body => body.Contains(name, StringComparison.Ordinal))),
                $"{name} is pushed", TimeSpan.FromSeconds(15));
        }

        received.Should().Contain(body => body.Contains("apikeymgmt-api", StringComparison.Ordinal));
        // 不用集合斷言：失敗訊息會印出整包內容。
        received.Any(body => body.Contains("Username=", StringComparison.OrdinalIgnoreCase)).Should().BeFalse();
    }

    [Fact]
    public void WithoutAnEndpoint_NothingIsCollected()
        => fixture.Factory.Services.GetService<MeterProvider>().Should().BeNull();

    private static async Task<WebApplication> StartReceiverAsync(ConcurrentQueue<string> received)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.Run(async context =>
        {
            // protobuf 的字串以 UTF-8 原樣出現，不必解碼就能比對名稱。
            using var body = new StreamReader(context.Request.Body, Encoding.Latin1);
            received.Enqueue(await body.ReadToEndAsync(context.RequestAborted));
        });
        await app.StartAsync();

        return app;
    }
}
