using System.Net.Http.Json;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Notifications;

/// <summary>POSTs the notification as JSON. A delivery failure is logged and reported, never thrown.</summary>
public sealed partial class WebhookNotificationSender(
    IHttpClientFactory clients,
    Uri url,
    ILogger<WebhookNotificationSender> logger) : INotificationSender
{
    public async Task<bool> SendAsync(Notification notification, CancellationToken cancel = default)
    {
        try
        {
            using var client = clients.CreateClient(nameof(WebhookNotificationSender));
            using var response = await client.PostAsJsonAsync(url, notification, cancel);
            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            // 通知失敗不得影響警報本身（含逾時）。
            // 例外訊息可能帶網址，只記分類。
            var cause = ex is HttpRequestException { StatusCode: { } status }
                ? $"HTTP {(int)status}"
                : ex.GetType().Name;
            LogFailed(logger, notification.TenantId, notification.Subject, cause);
            return false;
        }
    }

    [LoggerMessage(LogLevel.Error, "Webhook notification for tenant {TenantId} failed: {Subject} ({Cause})")]
    private static partial void LogFailed(ILogger logger, string tenantId, string subject, string cause);
}
