using System.Globalization;
using System.Text;
using ApiKeyManagement.KeyLifecycle.Domain;
using ApiKeyManagement.SharedKernel.Contracts;

namespace ApiKeyManagement.KeyLifecycle.NotifyKeyHolders;

/// <summary>One message per tenant and round. Identifies keys, never their secrets.</summary>
internal static class KeyNotifications
{
    private const int ListedKeys = 20;

    public static Notification Expiring(string tenantId, IReadOnlyList<NoticeKey> keys)
        => Build(
            tenantId, "KEY_EXPIRING", $"API 金鑰即將到期：{keys.Count} 把",
            $"有 {keys.Count} 把金鑰即將到期。快到期要建立新金鑰並換過去，輪替不會延長效期。",
            keys, key => string.Create(CultureInfo.InvariantCulture, $"到期日 {key.ExpiresAt.UtcDateTime:yyyy-MM-dd} UTC"));

    public static Notification Unused(
        string tenantId, IReadOnlyList<NoticeKey> keys, int unusedDays, int? suspendAfterDays)
    {
        var summary = $"有 {keys.Count} 把金鑰超過 {unusedDays} 天沒有使用。不需要的請撤銷。";
        if (suspendAfterDays is { } days)
            summary += $"{days} 天後仍未使用會自動暫停，租戶管理員可以恢復。";

        return Build(
            tenantId, "KEY_UNUSED", $"API 金鑰久未使用：{keys.Count} 把", summary, keys, LastUse);
    }

    public static Notification Suspended(string tenantId, IReadOnlyList<NoticeKey> keys, int graceDays)
        => Build(
            tenantId, "KEY_SUSPENDED_UNUSED", $"API 金鑰已因久未使用暫停：{keys.Count} 把",
            $"有 {keys.Count} 把金鑰久未使用，通知後 {graceDays} 天仍未使用，系統已暫停，目前呼叫會被拒絕。"
                + $"仍需要的請由租戶管理員恢復（POST /api/v1/tenants/{tenantId}/keys/{{keyId}}/resume），"
                + "恢復後重新起算；不需要的請撤銷。",
            keys, LastUse, severity: "High");

    private static string LastUse(NoticeKey key)
        => key.LastUsedAt is { } used
            ? string.Create(CultureInfo.InvariantCulture, $"最後使用 {used.UtcDateTime:yyyy-MM-dd} UTC")
            : "從未使用";

    private static Notification Build(
        string tenantId, string type, string subject, string summary, IReadOnlyList<NoticeKey> keys,
        Func<NoticeKey, string> detail, string severity = "Medium")
    {
        var message = new StringBuilder(summary);
        foreach (var key in keys.Take(ListedKeys))
        {
            message.Append(
                CultureInfo.InvariantCulture,
                $"\n- {key.Name}（{key.KeyId}，Consumer {key.ConsumerId}）：{detail(key)}");
        }

        if (keys.Count > ListedKeys)
            message.Append(CultureInfo.InvariantCulture, $"\n另有 {keys.Count - ListedKeys} 把未列出。");

        return new Notification(
            tenantId, subject, message.ToString(), new Dictionary<string, string>
            {
                ["type"] = type,
                ["severity"] = severity,
                ["keyCount"] = keys.Count.ToString(CultureInfo.InvariantCulture),
                ["recipientRole"] = "TenantAdmin",
            });
    }
}
