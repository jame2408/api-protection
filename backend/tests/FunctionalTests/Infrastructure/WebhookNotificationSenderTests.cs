using System.Net;
using ApiKeyManagement.Infrastructure.Notifications;
using ApiKeyManagement.SharedKernel.Contracts;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
    }

    [Fact]
    public async Task Send_WhenTheReceiverFails_ReportsItWithoutThrowing()
    {
        using var handler = new StubHandler(HttpStatusCode.InternalServerError);

        var delivered = await Sender(handler).SendAsync(Sample);

        delivered.Should().BeFalse();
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

    private static WebhookNotificationSender Sender(StubHandler handler) => new(
        new StubFactory(handler), new Uri("http://localhost/hook"),
        NullLogger<WebhookNotificationSender>.Instance);

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status);
        }
    }
}
