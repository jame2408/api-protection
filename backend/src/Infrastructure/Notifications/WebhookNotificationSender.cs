using System.Diagnostics.Metrics;
using System.Net.Http.Json;
using ApiKeyManagement.SharedKernel.Contracts;
using Microsoft.Extensions.Logging;

namespace ApiKeyManagement.Infrastructure.Notifications;

/// <summary>POSTs the notification as JSON. A delivery failure is logged and reported, never thrown.</summary>
public sealed partial class WebhookNotificationSender : INotificationSender
{
    public const string MeterName = "ApiKeyManagement.Notifications";

    private readonly IHttpClientFactory _clients;
    private readonly Uri _url;
    private readonly ILogger<WebhookNotificationSender> _logger;
    private long _failed;

    public WebhookNotificationSender(
        IHttpClientFactory clients, Uri url, IMeterFactory meterFactory, ILogger<WebhookNotificationSender> logger)
    {
        _clients = clients;
        _url = url;
        _logger = logger;
        // webhook 壞掉時沒有人會收到通知，只能靠指標發現。
        meterFactory.Create(MeterName).CreateObservableCounter(
            "apikeymgmt.notifications.failed", () => Interlocked.Read(ref _failed));
    }

    public async Task<bool> SendAsync(Notification notification, CancellationToken cancel = default)
    {
        try
        {
            using var client = _clients.CreateClient(nameof(WebhookNotificationSender));
            using var content = JsonContent.Create(notification);
            // 先算出長度：預設以 chunked 傳送，不少 webhook 接收端讀不到內容。
            await content.LoadIntoBufferAsync(cancel);
            using var response = await client.PostAsync(_url, content, cancel);
            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            // 通知失敗不得影響警報本身（含逾時）。
            // 例外訊息可能帶網址，只記分類。
            var cause = ex switch
            {
                HttpRequestException { StatusCode: { } status } => $"HTTP {(int)status}",
                // 例如 SecureConnectionError（憑證）、NameResolutionError、ConnectionError。
                HttpRequestException { HttpRequestError: not HttpRequestError.Unknown } failure =>
                    failure.HttpRequestError.ToString(),
                _ => ex.GetType().Name,
            };
            Interlocked.Increment(ref _failed);
            LogFailed(_logger, notification.TenantId, notification.Subject, cause);
            return false;
        }
    }

    [LoggerMessage(LogLevel.Error, "Webhook notification for tenant {TenantId} failed: {Subject} ({Cause})")]
    private static partial void LogFailed(ILogger logger, string tenantId, string subject, string cause);
}
