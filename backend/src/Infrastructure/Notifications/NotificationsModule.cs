using System.Diagnostics.Metrics;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Notifications;

public static class NotificationsModule
{
    private static readonly TimeSpan WebhookTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Webhook when "Notifications:WebhookUrl" is set, otherwise the log.</summary>
    public static IServiceCollection AddNotifications(
        this IServiceCollection services, IConfiguration configuration)
    {
        var url = configuration["Notifications:WebhookUrl"];
        if (string.IsNullOrWhiteSpace(url))
        {
            services.AddHostedService<MissingWebhookWarning>();
            return services.AddSingleton<INotificationSender, LogNotificationSender>();
        }

        // 內建的 HTTP 日誌會記下完整網址，而 webhook 網址常內含權杖。
        services.AddHttpClient(nameof(WebhookNotificationSender), client => client.Timeout = WebhookTimeout)
            .RemoveAllLoggers()
            // 跟著轉址會把 POST 變成 GET，對方回 2xx 就誤以為通知到了；3xx 一律算失敗。
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });

        return services.AddSingleton<INotificationSender>(sp => new WebhookNotificationSender(
            sp.GetRequiredService<IHttpClientFactory>(),
            new Uri(url),
            sp.GetRequiredService<IMeterFactory>(),
            sp.GetRequiredService<ILogger<WebhookNotificationSender>>()));
    }
}
