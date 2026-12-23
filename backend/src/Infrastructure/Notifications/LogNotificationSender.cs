using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Notifications;

/// <summary>Stand-in until a real notification channel exists.</summary>
public sealed partial class LogNotificationSender(ILogger<LogNotificationSender> logger) : INotificationSender
{
    public Task<bool> SendAsync(Notification notification, CancellationToken cancel = default)
    {
        // 沒有其他通道時，Critical 通知要能被 Error 告警抓到。
        var level = notification.Data.GetValueOrDefault("severity") == nameof(Severity.Critical)
            ? LogLevel.Error
            : LogLevel.Information;
        LogNotification(logger, level, notification.TenantId, notification.Subject, notification.Message);

        return Task.FromResult(true);
    }

    [LoggerMessage("Notification for tenant {TenantId}: {Subject} — {Message}")]
    private static partial void LogNotification(
        ILogger logger, LogLevel level, string tenantId, string subject, string message);
}
