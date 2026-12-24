using System.Globalization;
using System.Text;
using ApiKeyManagement.Monitoring.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.Monitoring.EvaluateSecurityAlerts;

/// <summary>One message for everything a rule has waiting.</summary>
internal static class SecurityAlertNotification
{
    public const int ListedTargets = 10;

    public static TimeSpan MinimumInterval { get; } = TimeSpan.FromMinutes(5);

    public static Notification For(SecurityAlertDefinition definition, PendingNotifications pending)
    {
        var message = new StringBuilder(string.Create(
            CultureInfo.InvariantCulture,
            $"{definition.Title}（{definition.Type}）：{pending.Total} 個告警，累計 {pending.Count} 次。"));
        var label = definition.TargetKind switch
        {
            AlertTargetKind.SourceIp => "來源 IP",
            AlertTargetKind.Subject => "使用者",
            _ => "金鑰",
        };
        foreach (var alert in pending.Busiest)
        {
            var target = alert.Target.Length == 0 ? "來源分散或不明" : alert.Target;
            message.Append(CultureInfo.InvariantCulture,
                $"\n- {label} {target}：{alert.Count} 次，{alert.FirstSeenAt:yyyy-MM-dd HH:mm:ss} 至 {alert.LastSeenAt:yyyy-MM-dd HH:mm:ss} UTC");
        }

        if (pending.Total > pending.Busiest.Count)
        {
            message.Append(
                CultureInfo.InvariantCulture, $"\n另有 {pending.Total - pending.Busiest.Count} 個目標未列出。");
        }

        var data = new Dictionary<string, string>
        {
            ["type"] = definition.Type,
            ["severity"] = definition.Severity.ToString(),
            ["alertCount"] = pending.Total.ToString(CultureInfo.InvariantCulture),
            ["recipientRole"] = "SecurityAdmin",
        };
        if (pending is { Total: 1, Busiest: [var single] })
        {
            data["alertId"] = single.Id.ToString();
            data["count"] = single.Count.ToString(CultureInfo.InvariantCulture);
            if (single.Target.Length > 0)
                data["target"] = single.Target;
        }

        return new Notification(
            SecurityAlertSettings.PlatformId, $"安全事件告警：{definition.Title}", message.ToString(), data);
    }
}
