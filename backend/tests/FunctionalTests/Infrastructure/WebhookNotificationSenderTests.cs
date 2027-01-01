using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using ApiKeyManagement.Infrastructure.Notifications;
using ApiKeyManagement.SharedKernel.Contracts;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApiKeyManagement.FunctionalTests.Infrastructure;

public class WebhookNotificationSenderTests
{
    private static readonly Notification Sample = new(
        "tenant-A", "subject", "message", new Dictionary<string, string> { ["keyId"] = "k-1" });

    [Fact]
    public async Task Send_PostsTheNotificationAsJson()
    {
        using var handler = new StubHandler(HttpStatusCode.OK);

        (await Sender(handler).SendAsync(Sample)).Should().BeTrue();

        handler.Body.Should().Contain("\"tenantId\":\"tenant-A\"").And.Contain("\"keyId\":\"k-1\"");
        handler.HadLength.Should().BeTrue("many receivers cannot read a chunked body");
    }

    [Fact]
    public async Task Send_WhenTheReceiverFails_ReportsItWithoutThrowing()
    {
        using var handler = new StubHandler(HttpStatusCode.InternalServerError);

        var delivered = await Sender(handler).SendAsync(Sample);

        delivered.Should().BeFalse();
    }

    // 跟著轉址會把 POST 改成 GET，2xx 就誤以為送到了。
    [Theory]
    [InlineData(StatusCodes.Status302Found)]
    [InlineData(StatusCodes.Status307TemporaryRedirect)]
    public async Task Send_DoesNotFollowARedirect_AndReportsTheFailure(int status)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseUrls("http://127.0.0.1:0");
        await using var receiver = builder.Build();
        var paths = new ConcurrentQueue<string>();
        receiver.Run(context =>
        {
            paths.Enqueue(context.Request.Path);
            if (context.Request.Path == "/hook")
            {
                context.Response.StatusCode = status;
                context.Response.Headers.Location = "/elsewhere";
            }

            return Task.CompletedTask;
        });
        await receiver.StartAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Notifications:WebhookUrl"] = receiver.Urls.Single() + "/hook",
            })
            .Build();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddNotifications(configuration)
            .BuildServiceProvider();

        var delivered = await services.GetRequiredService<INotificationSender>().SendAsync(Sample);

        delivered.Should().BeFalse();
        paths.Should().Equal("/hook");
    }

    [Theory]
    [InlineData(null, typeof(LogNotificationSender))]
    [InlineData("http://localhost/hook", typeof(WebhookNotificationSender))]
    public void ConfiguredUrl_SelectsTheWebhook(string? url, Type expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:WebhookUrl"] = url })
            .Build();
        using var services = new ServiceCollection()
            .AddLogging()
            .AddNotifications(configuration)
            .BuildServiceProvider();

        services.GetRequiredService<INotificationSender>().Should().BeOfType(expected);
    }

    // 值班時要分得出是憑證、名稱解析還是連線問題。
    [Fact]
    public async Task AFailedConnection_IsLoggedWithItsKind()
    {
        var log = new CapturingLoggerProvider();
        var collection = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(log))
            .AddNotifications(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Notifications:WebhookUrl"] = "https://hooks.example.test/hook",
                })
                .Build());
        collection.AddHttpClient(nameof(WebhookNotificationSender))
            .ConfigurePrimaryHttpMessageHandler(() => new UntrustedCertificateHandler());
        await using var services = collection.BuildServiceProvider();

        await services.GetRequiredService<INotificationSender>().SendAsync(Sample);

        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error)
            .Which.Message.Should().EndWith("(SecureConnectionError)");
    }

    // 網址常內含權杖：成功與失敗都不得寫進日誌。
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(null)]
    public async Task TheUrl_NeverReachesTheLog(HttpStatusCode? status)
    {
        var log = new CapturingLoggerProvider();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Notifications:WebhookUrl"] = "https://hooks.example.test/T0/topsecret?token=topsecret",
            })
            .Build();
        var collection = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(log).SetMinimumLevel(LogLevel.Trace))
            .AddNotifications(configuration);
        collection.AddHttpClient(nameof(WebhookNotificationSender))
            .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(status));
        await using var services = collection.BuildServiceProvider();

        await services.GetRequiredService<INotificationSender>().SendAsync(Sample);

        log.Entries.Should().NotContain(e => e.Message.Contains("topsecret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutAWebhook_TheStartupWarningSaysThatKeyNoticesAreOff()
    {
        var log = new CapturingLoggerProvider();
        await using var services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(log))
            .AddNotifications(new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        var warning = services.GetServices<IHostedService>().OfType<BackgroundService>().Single();
        await warning.StartAsync(CancellationToken.None);
        // 啟動只是排進執行緒池，要等它跑完。
        await warning.ExecuteTask!;

        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning)
            .Which.Message.Should().Contain("Notifications:WebhookUrl").And.Contain("unused keys are not suspended");
    }

    [Theory]
    [InlineData("Critical", LogLevel.Error)]
    [InlineData("High", LogLevel.Warning)]
    [InlineData("Medium", LogLevel.Information)]
    public async Task WithoutAWebhook_TheLogLevelShowsTheSeverity(string severity, LogLevel expected)
    {
        var log = new CapturingLoggerProvider();
        using var loggers = LoggerFactory.Create(logging => logging.AddProvider(log));
        var notification = Sample with { Data = new Dictionary<string, string> { ["severity"] = severity } };

        await new LogNotificationSender(loggers.CreateLogger<LogNotificationSender>()).SendAsync(notification);

        log.Entries.Should().ContainSingle().Which.Level.Should().Be(expected);
    }

    private static WebhookNotificationSender Sender(StubHandler handler)
    {
        var meters = new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();

        return new(
            new StubFactory(handler), new Uri("http://localhost/hook"), meters,
            NullLogger<WebhookNotificationSender>.Instance);
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class UntrustedCertificateHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException(HttpRequestError.SecureConnectionError);
    }

    /// <param name="status">Null fails the connection with a message that repeats the address.</param>
    private sealed class StubHandler(HttpStatusCode? status) : HttpMessageHandler
    {
        public string Body { get; private set; } = string.Empty;

        public bool HadLength { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // 要在讀內容之前看：讀取本身就會算出長度。
            HadLength = request.Content!.Headers.ContentLength is not null;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return status is { } code
                ? new HttpResponseMessage(code)
                : throw new HttpRequestException($"Cannot reach {request.RequestUri}");
        }
    }
}
