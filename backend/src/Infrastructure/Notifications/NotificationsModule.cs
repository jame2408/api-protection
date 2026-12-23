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

        services.AddHttpClient(nameof(WebhookNotificationSender), client => client.Timeout = WebhookTimeout);

        return services.AddSingleton<INotificationSender>(sp => new WebhookNotificationSender(
            sp.GetRequiredService<IHttpClientFactory>(),
            new Uri(url),
            sp.GetRequiredService<ILogger<WebhookNotificationSender>>()));
    }
}
