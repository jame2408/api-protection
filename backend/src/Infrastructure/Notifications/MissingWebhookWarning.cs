using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Notifications;

/// <summary>Says once, at startup, that nobody will be paged.</summary>
public sealed partial class MissingWebhookWarning(ILogger<MissingWebhookWarning> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogMissing(logger);

        return Task.CompletedTask;
    }

    [LoggerMessage(
        LogLevel.Warning, "Notifications:WebhookUrl is not set; notifications are only written to the log")]
    private static partial void LogMissing(ILogger logger);
}
