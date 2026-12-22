using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Notifications;

/// <summary>Stand-in until a real notification channel exists.</summary>
public sealed partial class LogNotificationSender(ILogger<LogNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(Notification notification, CancellationToken cancel = default)
    {
        LogNotification(logger, notification.TenantId, notification.Subject, notification.Message);

        return Task.CompletedTask;
    }

    [LoggerMessage(LogLevel.Information, "Notification for tenant {TenantId}: {Subject} — {Message}")]
    private static partial void LogNotification(ILogger logger, string tenantId, string subject, string message);
}
