using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Notifications;

/// <summary>Stand-in until a real notification channel exists.</summary>
public sealed partial class LogNotificationSender(ILogger<LogNotificationSender> logger) : INotificationSender
{
    public bool ReachesPeople => false;

    public Task<bool> SendAsync(Notification notification, CancellationToken cancel = default)
    {
        // 沒有其他通道時，只能從日誌等級看出嚴重度；Critical 要能被 Error 告警抓到。
        var level = notification.Data.GetValueOrDefault("severity") switch
        {
            nameof(Severity.Critical) => LogLevel.Error,
            nameof(Severity.High) => LogLevel.Warning,
            _ => LogLevel.Information,
        };
        LogNotification(logger, level, notification.TenantId, notification.Subject, notification.Message);

        return Task.FromResult(true);
    }

    [LoggerMessage("Notification for tenant {TenantId}: {Subject} — {Message}")]
    private static partial void LogNotification(
        ILogger logger, LogLevel level, string tenantId, string subject, string message);
}
